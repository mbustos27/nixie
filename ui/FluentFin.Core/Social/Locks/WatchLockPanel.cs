using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Social.Locks;

/// <summary>
/// Nixie 1.26 (Watch together lock): what the player's page shows while a lock holds its title: with whom it is watched, what is missing, and one press that
/// gets it: Join when the friend's invite waits (no card has a place over a player), else the one-click invite, or Friends turned on. Made on the window's thread. It only shows and invites; whether the title may play is the gate's.
/// </summary>
public sealed partial class WatchLockPanel : ObservableObject, IDisposable
{
	public const string FriendsOffText = "Friends is off.";

	private readonly WatchFlow _flow;
	private readonly WatchTogetherSession _session;
	private readonly FriendsSwitch _friends;
	private readonly ScreenThread _screen = new();
	private LockHold? _hold;
	private Func<Task<WatchTitleRef?>> _title = () => Task.FromResult<WatchTitleRef?>(null);
	private Action _leave = () => { };
	private bool _invited; // the invite that is out, or the party being joined, is this panel's
	private bool _joins; // the last press was Join
	private string? _offered; // the friend's invite that was shown last
	private bool _busy;
	private string? _said; // why the last press came to nothing

	public WatchLockPanel(WatchFlow flow, WatchTogetherSession session, FriendsSwitch friends)
	{
		(_flow, _session, _friends) = (flow, session, friends);
		flow.Changed += Look;
		session.Changed += Look;
		flow.InboxChanged += Look;
	}

	[ObservableProperty]
	public partial bool IsOpen { get; private set; }

	/// <summary>The title's name, as its lock has it.</summary>
	[ObservableProperty]
	public partial string Title { get; private set; } = "";

	[ObservableProperty]
	public partial string Line { get; private set; } = "";

	/// <summary>What is missing, or how the invite is doing; empty when the line says it all.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasDetail))]
	public partial string Detail { get; private set; } = "";

	public bool HasDetail => Detail.Length > 0;

	[ObservableProperty]
	public partial string PrimaryText { get; private set; } = "";

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(PrimaryCommand))]
	public partial bool CanPrimary { get; private set; }

	/// <summary>The press joins the friend's invite. Set after the rest, for the keyboard to go to it.</summary>
	[ObservableProperty]
	public partial bool IsJoin { get; private set; }

	/// <param name="title">What the friend is asked to watch, read when they are invited.</param>
	/// <param name="leave">Not now: back to where the play was asked for.</param>
	public void Show(LockHold hold, Func<Task<WatchTitleRef?>> title, Action leave)
	{
		if (!IsOpen || _hold?.Lock.Id != hold.Lock.Id)
		{
			(_invited, _joins, _said) = (false, false, null);
		}

		(_hold, _title, _leave) = (hold, title, leave);
		Look();
		IsOpen = true;
	}

	/// <summary>The title may play, or the page is left: an invite that was accepted goes on, one nobody answered is taken back.</summary>
	public void Hide()
	{
		if (!IsOpen)
		{
			return;
		}

		IsOpen = false;
		if (_invited && _session is { IsActive: true, IsConnected: false })
		{
			_session.Leave(null);
		}

		(_hold, _invited) = (null, false);
	}

	private PendingWatch? InviteOf(LockHold hold) => _flow.InviteFrom(friend => hold.Lock.IsWith(friend.Id));

	private void Look() => _screen.Run(() =>
	{
		if (_hold is not { } hold)
		{
			return;
		}

		var name = hold.Lock.FriendName;
		Title = hold.Lock.Title.Name;
		Line = WatchLockText.Together(hold.Lock);
		if (!_flow.InboxOn)
		{
			(Detail, PrimaryText, CanPrimary, IsJoin) = (FriendsOffText, "Turn on", !_busy, false);
			return;
		}

		var waits = _invited && _session.IsActive;
		if (InviteOf(hold) is { } invite)
		{
			if (_offered != invite.Invite)
			{
				(_offered, _said) = (invite.Invite, null); // what was said before was about another press
			}

			Detail = _said ?? (_session.IsActive && !waits ? $"Joining {name} ends the watch party you are in." : invite.Text);
			(PrimaryText, CanPrimary) = ($"Join {name}", !_busy);
			IsJoin = CanPrimary;
			return;
		}

		PrimaryText = _joins && (_busy || _session.IsActive) ? $"Join {name}" : $"Invite {name}";
		CanPrimary = !_busy && !waits;
		IsJoin = false;
		Detail = waits || (_invited && _said is null) ? _session.Status.Replace(PartyText.RoomNeeds, "", StringComparison.Ordinal).Trim() // also after it ended: "Bob can't right now". Not the other ways to connect: a party by a pasted code doesn't count
			: _said ?? (_session.IsActive ? $"Inviting {name} ends the watch party you are in."
			: hold.Gap switch
			{
				PartyGap.FriendLeft => $"{name} left the watch party.",
				PartyGap.Lost => $"{name}'s connection was lost.",
				_ => _flow.HasNewerTwin(hold.Lock.FriendId) ? WatchLockText.Earlier(hold.Lock) : "",
			});
	});

	/// <summary>Joins the friend's invite, invites them, or turns Friends on.</summary>
	[RelayCommand(CanExecute = nameof(CanPrimary))]
	private async Task Primary()
	{
		if (_hold is not { } hold || _busy)
		{
			return;
		}

		_busy = true;
		Look();
		try
		{
			if (!_flow.InboxOn)
			{
				var says = _friends.SaysWhenOn;
				await _friends.SetAsync(true);
				_said = says.Length > 0 ? says : null;
				return;
			}

			if (InviteOf(hold) is { } invite)
			{
				(_said, _joins) = (null, true);
				_said = await _flow.JoinAsync(invite, opens: false); // the page waits with the title already
			}
			else
			{
				_joins = false;
				var title = await _title();
				if (!ReferenceEquals(_hold, hold) || InboxAddress.TryParse(hold.Lock.Friend) is not { } friend)
				{
					return; // left meanwhile
				}

				_said = null;
				_said = await _flow.InviteAsync(friend, title);
			}

			_invited = _said is null;
			if (_invited && !IsOpen && _session is { IsActive: true, IsConnected: false })
			{
				_session.Leave(null); // Not now, pressed while it was on its way
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_said = _joins ? WatchFlow.AnswerNotSentText : WatchFlow.NotSentText;
		}
		finally
		{
			_busy = false;
			Look();
		}
	}

	[RelayCommand]
	private void NotNow()
	{
		if (!IsOpen)
		{
			return;
		}

		var leave = _leave;
		Hide();
		leave();
	}

	public void Dispose()
	{
		Hide();
		_flow.Changed -= Look;
		_session.Changed -= Look;
		_flow.InboxChanged -= Look;
	}
}
