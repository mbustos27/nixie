using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.23.12: a film's or an episode's page hears its own title's user data (<see cref="ItemUserData.Changed"/>) while it is
/// shown: its Watched button, a menu's Reset watch progress, another surface, or the play that just ended, whose place the server
/// has only a moment after Back. The page's record takes it and the page says so (Play's label, Play from start, the time left).
/// Before, only the page's header took it: Play said "Play" after a film was stopped part way, and "Resume at 1:30" after it was
/// marked watched, until R.
/// </summary>
/// <param name="shown">The page's record; null before it is in.</param>
/// <param name="told">Says what the page reads from the record has changed.</param>
internal sealed class OwnUserData(Func<BaseItemDto?> shown, Action told)
{
	/// <summary>The most times one read of the title is asked: a word that comes while it is on its way makes it out of date.</summary>
	private const int MostReads = 3;

	private Guid _id;
	private int _heard;
	private UserItemDataDto? _told;

	/// <summary>The page is shown (opened, or back): hears <paramref name="id"/> until <see cref="Stop"/>.</summary>
	public void Listen(Guid id)
	{
		_id = id;
		_told = null;
		ItemUserData.Changed -= OnChanged;
		ItemUserData.Changed += OnChanged;
	}

	/// <summary>The page was left: a page not shown hears nothing (it is read again as it comes back).</summary>
	public void Stop() => ItemUserData.Changed -= OnChanged;

	/// <summary>
	/// The title as the server has it. Asked again when its user data was told while the answer was on its way: that answer may be
	/// from before it (Back from the player asks at once; the play's own place reaches the server, and is told, meanwhile).
	/// </summary>
	/// <remarks>
	/// An answer in hand is never given up for a later read that fails, nor for being out of date after the last read: it is shown with the
	/// user data told since.
	/// </remarks>
	/// <param name="newest">Whether this read is still the page's newest (LoadState); an older one isn't asked again.</param>
	public async Task<BaseItemDto?> Read(Func<Task<BaseItemDto?>> ask, Func<bool>? newest = null)
	{
		BaseItemDto? inHand = null;
		for (var reads = 1; ; reads++)
		{
			var heard = _heard;
			BaseItemDto? answer;
			try
			{
				answer = await ask();
			}
			catch (Exception) when (inHand is not null)
			{
				answer = null;
			}

			if (answer is null)
			{
				return AsTold(inHand);
			}

			if (heard == _heard)
			{
				return answer;
			}

			inHand = answer;
			if (reads == MostReads || newest?.Invoke() == false)
			{
				return AsTold(inHand);
			}
		}
	}

	private BaseItemDto? AsTold(BaseItemDto? answer)
	{
		if (answer is not null && _told is { } data)
		{
			answer.UserData = data;
		}

		return answer;
	}

	private void OnChanged(object? sender, ItemUserDataChangedEventArgs e)
	{
		if (e.Failed || e.ItemId != _id)
		{
			return; // (a refused mark changed nothing)
		}

		if (!e.ToldAgain)
		{
			_heard++; // (a mark from before Back, told again to the page: the read Back asked is not from before it)
			_told = e.UserData;
		}

		if (shown() is { } dto && dto.Id == _id)
		{
			dto.UserData = e.UserData;
			told();
		}
	}
}
