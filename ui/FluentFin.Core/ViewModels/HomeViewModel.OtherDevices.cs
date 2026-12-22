using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.WhatsNew;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>Nixie 1.21: one card of Home's "On your other devices": what plays there, updated in place, so the keyboard stays on it.</summary>
public sealed partial class OtherDeviceCard : ObservableObject
{
	private readonly Func<OtherDeviceCard, Task> _open;

	internal OtherDeviceCard(OtherDevicePlay play, Func<OtherDeviceCard, Task> open)
	{
		Play = play;
		_open = open;
	}

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Status), nameof(Progress), nameof(HasProgress), nameof(Spoken))]
	public partial OtherDevicePlay Play { get; private set; }

	/// <summary>The title it is of: another title on the same device is another card.</summary>
	internal (string Device, Guid? Item) Key => (Play.Key, Play.Item.Id);

	public BaseItemDto Dto => Play.Item;

	/// <summary>Whose poster the card shows.</summary>
	public BaseItemDto Poster => Posters.Of(Play.Item);

	public string Device => Play.Device;

	/// <summary>The show's or the film's name.</summary>
	public string Title => Play.Item is { Type: BaseItemDto_Type.Episode, SeriesName: { Length: > 0 } show } ? show : Play.Item.Name?.Trim() ?? "";

	/// <summary>"S1 E4 · The Fight"; empty for a film.</summary>
	public string Detail => Play.Item.Type == BaseItemDto_Type.Episode ? ItemLabels.EpisodeTitle(Play.Item) : "";

	public string Status => Play.Status;

	public double Progress => Play.Progress ?? 0;

	public bool HasProgress => Play.Progress is not null;

	/// <summary>What a press does: continues it here, or opens its page when it can't be (live TV, music).</summary>
	public string Action => Play.CanContinue ? "Continue here" : "Details";

	/// <summary>What Narrator says: the action first, then the title, the device and where it is.</summary>
	public string Spoken => string.Join(", ", new[] { $"{Action}: {Title}", Detail, $"on {Device}", Status }.Where(x => x.Length > 0));

	internal void Update(OtherDevicePlay newer) => Play = newer;

	/// <summary>The card's press (<see cref="HomeViewModel.ContinueHere"/>).</summary>
	[RelayCommand]
	public Task Open() => _open(this);
}

/// <summary>
/// Nixie 1.21 (On your other devices): Home's row of what the user's other devices play, with Continue here. Jellyfin's session list
/// (<c>GET /Sessions</c>); Silo's has no documented read, so a Silo sign-in has no row. Asked once Home is drawn, and again while it is on
/// screen, by the row itself (<c>OtherDevicesPulse</c>): Home's own load never asks for it.
/// </summary>
public partial class HomeViewModel
{
	/// <summary>The row's title.</summary>
	public const string OtherDevicesTitle = "On your other devices";

	/// <summary>How often the row is read again while Home is on screen.</summary>
	public static readonly TimeSpan OtherDevicesEvery = TimeSpan.FromSeconds(30);

	public ObservableCollection<OtherDeviceCard> OtherDeviceCards { get; } = [];

	[ObservableProperty]
	public partial bool HasOtherDevices { get; set; }

	private bool _askingDevices;
	private DateTimeOffset _devicesRead;

	/// <summary>Nothing is asked while it holds: the display off, standby, the window minimised (design rule 5).</summary>
	internal PauseGate DevicesPause { get; set; } = PauseGate.App;

	/// <summary>Reads what plays on the user's other devices. One read at a time; never throws; an answer for a Home left or another sign-in is dropped, and a read that failed leaves the row as it is, until the last good one is <see cref="OtherDevices.Stale"/> old.</summary>
	public async Task RefreshOtherDevices()
	{
		if (!_shown || _askingDevices || DevicesPause.Paused)
		{
			return;
		}

		_askingDevices = true;
		var session = Session;
		try
		{
			var sessions = await JellyfinClient.GetActiveSessions();
			if (!_shown || Session != session)
			{
				return;
			}

			var now = _time.GetUtcNow();
			if (sessions is not null)
			{
				_devicesRead = now;
				ShowOtherDevices(OtherDevices.Of(sessions, session.User, SessionInfo.DeviceId, now));
			}
			else if (now - _devicesRead > OtherDevices.Stale)
			{
				ShowOtherDevices([]);
			}
		}
		catch (Exception)
		{
			// the row is an extra: it stays as it is
		}
		finally
		{
			_askingDevices = false;
		}
	}

	/// <summary>Reads the row again as soon as the pause ends, through <paramref name="onPage"/> (the pause ends on any thread); until disposed.</summary>
	public IDisposable RefreshAfterPause(Action<Action> onPage)
	{
		var gate = DevicesPause;
		void Changed(bool paused)
		{
			if (!paused)
			{
				onPage(() => _ = RefreshOtherDevices());
			}
		}

		gate.Changed += Changed;
		return System.Reactive.Disposables.Disposable.Create(() => gate.Changed -= Changed);
	}

	internal void ShowOtherDevices(IReadOnlyList<OtherDevicePlay> plays)
	{
		for (var i = OtherDeviceCards.Count - 1; i >= 0; i--)
		{
			if (!plays.Any(x => (x.Key, x.Item.Id) == OtherDeviceCards[i].Key))
			{
				OtherDeviceCards.RemoveAt(i);
			}
		}

		for (var i = 0; i < plays.Count; i++)
		{
			var at = -1;
			for (var j = i; j < OtherDeviceCards.Count && at < 0; j++)
			{
				at = OtherDeviceCards[j].Key == (plays[i].Key, plays[i].Item.Id) ? j : -1;
			}

			if (at < 0)
			{
				OtherDeviceCards.Insert(i, new OtherDeviceCard(plays[i], ContinueHere));
				continue;
			}

			if (at != i)
			{
				OtherDeviceCards.Move(at, i);
			}

			OtherDeviceCards[i].Update(plays[i]);
		}

		HasOtherDevices = OtherDeviceCards.Count > 0;
	}

	/// <summary>A card's press: the title from where the other device is, or its page when it can't be continued.</summary>
	public Task ContinueHere(OtherDeviceCard card)
	{
		if (card.Play.CanContinue)
		{
			return commands.ContinueHere(card.Dto, card.Play.Position);
		}

		commands.DisplayDto(card.Dto);
		return Task.CompletedTask;
	}
}
