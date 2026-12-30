using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Sync;

namespace FluentFin.Core.Social;

/// <summary>
/// One switch for friends: the friend inbox and friend status together. It was two, in two places (Settings, and More options on the Friends
/// page), and someone who found the first still saw nobody. The two settings stay apart underneath, so what a person had chosen before is kept:
/// with the inbox on and status off the switch reads on, status stays off, and <see cref="StatusIsOff"/> lets the page offer it. Sharing is
/// neither: what each friend sees is chosen for that friend, and nobody sees anything until then.
/// </summary>
public sealed class FriendsSwitch(FriendInbox inbox, FriendPresence? presence = null)
{
	/// <summary>By the switch: what the server can see, in one line. <see cref="DetailsText"/> is the whole of it.</summary>
	public const string ShortText = "Nixie's small server passes things between you and your friends. It sees your IP address, when your Nixie is on and which friends' PCs it talks to, never names or titles.";

	public const string DetailsText = "Friends can send you suggestions and watch invites, also while you are offline, and you see where friends are when they share it. "
		+ "This goes through a small server run for Nixie. The server sees that one PC wrote to another and when, when your Nixie is connected, and your IP address. "
		+ "Names, titles and everything else that is sent are encrypted, so it can't read them. Messages are deleted once read, or after 30 days. "
		+ "Each friend you add (16 at most) may leave their status for you there. "
		+ "A watch party that can't connect directly goes through it too. "
		+ NobodyYet
		+ "Turning Friends off tells friends you're offline and takes back what was shared; your friends stay on this PC.";

	private const string NobodyYet = "Nobody sees your status until you choose it on their card. ";

	private const string AsChosen = "Each friend sees of your status what you chose on their card, and sees it again each time Friends is turned on; a friend you haven't chosen for sees nothing. ";

	/// <summary><see cref="DetailsText"/> for this person: with choices kept from before, turning Friends on isn't sharing nothing.</summary>
	public string Details => presence is { SharesAnything: true } ? DetailsText.Replace(NobodyYet, AsChosen, StringComparison.Ordinal) : DetailsText;

	/// <summary>Said when Friends goes on with choices kept from before: sharing never starts again unsaid.</summary>
	public const string SharedAgainText = "Friends is on. What you had chosen to share with each friend counts again; it's on their card.";

	private volatile bool _wanted = inbox.Enabled;

	/// <summary>What to say to a person who turns it on now, wherever that is; empty with nothing chosen before. Every way to turn it on says it.</summary>
	public string SaysWhenOn => presence is { SharesAnything: true } ? SharedAgainText : "";

	/// <summary>Friends can reach this PC. Status may still be off, for someone who had it off before there was one switch.</summary>
	public bool IsOn => inbox.Enabled;

	/// <summary>The switch is on and friend status isn't: kept from before, or from a yes to a friend's link on an older Nixie.</summary>
	public bool StatusIsOff => inbox.Enabled && presence is { Enabled: false };

	/// <summary>
	/// On: both. Off: the inbox first, which takes back what friends were shown while the server can still be reached, and then status. The last
	/// press wins: an "off" that is still taking things back when the switch goes on again leaves status alone.
	/// </summary>
	public async Task SetAsync(bool on)
	{
		_wanted = on;
		if (on)
		{
			// both settings are written before the first wait, so the switch doesn't jump back
			await Task.WhenAll(presence?.SetEnabledAsync(true) ?? Task.CompletedTask, inbox.SetEnabledAsync(true)).ConfigureAwait(false);
			return;
		}

		await inbox.SetEnabledAsync(false).ConfigureAwait(false);
		if (!_wanted && presence is not null)
		{
			await presence.SetEnabledAsync(false).ConfigureAwait(false);
		}
	}

	/// <summary>Status for someone whose switch was on without it. It does nothing while the switch is off.</summary>
	public Task TurnOnStatusAsync() => StatusIsOff ? presence!.SetEnabledAsync(true) : Task.CompletedTask;
}

/// <summary>The switch as Settings shows it: the same one as on the Friends page, whichever of the two is pressed.</summary>
public sealed partial class FriendsSwitchViewModel(FriendsSwitch both, FriendInbox inbox) : ObservableObject
{
	private readonly ScreenThread _screen = new();

	public string ShortLine => FriendsSwitch.ShortText;

	public string DetailsLine => both.Details;

	/// <summary>What turning it on here did besides: what was chosen for friends before counts again.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNotice))]
	public partial string Notice { get; set; } = "";

	public bool HasNotice => Notice.Length > 0;

	public bool IsOn
	{
		get => both.IsOn;
		set
		{
			if (both.IsOn != value)
			{
				var says = value ? both.SaysWhenOn : "";
				_ = both.SetAsync(value);
				Notice = says;
				OnPropertyChanged();
			}
		}
	}

	/// <summary>The page is shown: the switch follows the Friends page and a friend's link until <see cref="Detach"/>.</summary>
	public void Attach()
	{
		inbox.Changed -= OnChanged;
		inbox.Changed += OnChanged;
		Notice = ""; // said at the last visit
		Follow();
	}

	public void Detach() => inbox.Changed -= OnChanged;

	private void OnChanged() => _screen.Run(Follow);

	private void Follow()
	{
		OnPropertyChanged(nameof(IsOn));
		OnPropertyChanged(nameof(DetailsLine));
		if (!both.IsOn)
		{
			Notice = ""; // turned off since, here or elsewhere
		}
	}
}
