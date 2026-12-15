using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Settings;

/// <summary>
/// Nixie 1.13 (habits; the owner, 2026-12-06: "let's work on making ease of use features toggleable, such as double click to full
/// screen"): what Nixie's player controls do by themselves, each a switch in Settings &gt; Playback and each on by default, as every
/// version before 1.13 did it. A double click on the video is full screen; a click on the video plays or pauses; the bars hide
/// after <see cref="HideControlsAfterSeconds"/> without input while playing; the mouse pointer hides with them. The wheel's own
/// switch is older (<see cref="SettingKeys.MouseWheelVolume"/>) and stays where it is kept. Kept on this PC; a player page reads
/// them as it starts (<c>VideoPlayerViewModel.CreateMpvControls</c>). With mpv's own controls mpv answers the mouse itself.
/// </summary>
public sealed record PlayerHabits
{
	/// <summary>Every habit on: what a new install, and every version before 1.13, has.</summary>
	public static PlayerHabits Default { get; } = new();

	/// <summary>A double click on the video toggles full screen. Off: it is one click (one play or pause at most).</summary>
	public bool DoubleClickFullScreen { get; init; } = true;

	/// <summary>A click on the video plays or pauses. Off: it only shows the controls.</summary>
	public bool ClickPauses { get; init; } = true;

	/// <summary>While playing, the bars hide after <see cref="HideControlsAfterSeconds"/> without input. Off: they stay up.</summary>
	public bool HideControls { get; init; } = true;

	/// <summary>How long the bars wait, one of <see cref="HideAfterChoices"/> (anything else reads as <see cref="DefaultHideSeconds"/>).</summary>
	public int HideControlsAfterSeconds
	{
		get;
		init => field = ValidSeconds(value);
	} = DefaultHideSeconds;

	/// <summary>The mouse pointer hides over the video when the bars hide. Off: it stays.</summary>
	public bool HideCursor { get; init; } = true;

	/// <summary>Nixie 1.15: after 3 episodes in a row or 2.5 hours with no press, playback pauses and asks "Still watching?" (<see cref="Mpv.StillWatching"/>). Off: never.</summary>
	public bool StillWatching { get; init; } = true;

	/// <summary>The wait before the bars hide, as the player's clock counts it.</summary>
	public TimeSpan HideAfter => TimeSpan.FromSeconds(HideControlsAfterSeconds);

	/// <summary>3 s: Jellyfin's web player, Stremio, YouTube (MpvControlsViewModel.HideAfter, since 1.1).</summary>
	public const int DefaultHideSeconds = 3;

	/// <summary>The waits Settings offers, in seconds.</summary>
	public static IReadOnlyList<int> HideAfterChoices { get; } = [2, 3, 5, 10];

	/// <summary>A wait Settings offers, else the default (a hand-edited or a future value).</summary>
	public static int ValidSeconds(int seconds) => HideAfterChoices.Contains(seconds) ? seconds : DefaultHideSeconds;

	// -- kept on this PC -----------------------------------------------------------------------------------------------------

	public static Key<bool> DoubleClickFullScreenKey { get; } = new("PlayerDoubleClickFullScreen", true);

	public static Key<bool> ClickPausesKey { get; } = new("PlayerClickPauses", true);

	public static Key<bool> HideControlsKey { get; } = new("PlayerHideControls", true);

	public static Key<int> HideControlsAfterSecondsKey { get; } = new("PlayerHideControlsAfterSeconds", DefaultHideSeconds);

	public static Key<bool> HideCursorKey { get; } = new("PlayerHideCursor", true);

	public static Key<bool> StillWatchingKey { get; } = new("PlayerStillWatching", true);

	/// <summary>What is kept; every habit on where nothing is (a new install, a settings file from before 1.13).</summary>
	public static PlayerHabits Read(ILocalSettingsService settings) => new()
	{
		DoubleClickFullScreen = settings.ReadSetting(DoubleClickFullScreenKey),
		ClickPauses = settings.ReadSetting(ClickPausesKey),
		HideControls = settings.ReadSetting(HideControlsKey),
		HideControlsAfterSeconds = settings.ReadSetting(HideControlsAfterSecondsKey),
		HideCursor = settings.ReadSetting(HideCursorKey),
		StillWatching = settings.ReadSetting(StillWatchingKey),
	};

	/// <summary>Keeps <paramref name="habits"/>, each habit that changed (an unchanged one is not written again).</summary>
	public static void Save(ILocalSettingsService settings, PlayerHabits habits)
	{
		var kept = Read(settings);
		if (kept.DoubleClickFullScreen != habits.DoubleClickFullScreen)
		{
			settings.SaveSetting(DoubleClickFullScreenKey.Name, habits.DoubleClickFullScreen);
		}

		if (kept.ClickPauses != habits.ClickPauses)
		{
			settings.SaveSetting(ClickPausesKey.Name, habits.ClickPauses);
		}

		if (kept.HideControls != habits.HideControls)
		{
			settings.SaveSetting(HideControlsKey.Name, habits.HideControls);
		}

		if (kept.HideControlsAfterSeconds != habits.HideControlsAfterSeconds)
		{
			settings.SaveSetting(HideControlsAfterSecondsKey.Name, habits.HideControlsAfterSeconds);
		}

		if (kept.HideCursor != habits.HideCursor)
		{
			settings.SaveSetting(HideCursorKey.Name, habits.HideCursor);
		}

		if (kept.StillWatching != habits.StillWatching)
		{
			settings.SaveSetting(StillWatchingKey.Name, habits.StillWatching);
		}
	}
}
