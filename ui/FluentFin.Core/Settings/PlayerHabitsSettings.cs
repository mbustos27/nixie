using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace FluentFin.Core.Settings;

/// <summary>Nixie 1.13 habits: one entry of "Hide them after": 3 and "3 seconds".</summary>
public sealed record HideAfterSecondsChoice(int Seconds, string Name)
{
	public override string ToString() => Name;
}

/// <summary>
/// Nixie 1.13 habits: Settings &gt; Playback's "In the player" group (Controls\PlayerHabitsSettingsPanel): a switch for each thing
/// Nixie's player controls do by themselves (<see cref="PlayerHabits"/>), each on by default, the wheel's older switch among them,
/// and how long the bars wait before they hide. Kept on this PC; the next player page uses them. The words are here, so the page
/// and its tests share them.
/// </summary>
public sealed partial class PlayerHabitsSettings(ISettings settings) : ObservableObject
{
	public const string GroupHeader = "In the player";

	// the review of wip/113-habits (Minor 2): which player each switch reaches; the wheel's card says Windows Media Player too
	public const string GroupNote = "What Nixie's player controls do with the mouse and by themselves. Each is on unless you turn it off. Only the wheel's switch reaches Windows Media Player too; mpv's own controls answer the mouse their own way.";

	public const string DoubleClickHeader = "Double-click the video for full screen";

	public const string DoubleClickDescription = "Off, a double click counts as one click. F and the Full screen button still go full screen.";

	public const string ClickHeader = "Click the video to pause or play";

	public const string ClickDescription = "Off, a click on the video only shows the controls. Space, K and the Play button still pause and play.";

	/// <summary>The wheel's switch, as Settings has said it since 1.1 (it was its own card under Playback).</summary>
	public const string WheelHeader = "Change the volume with the mouse wheel";

	public const string WheelDescription = "With Nixie's player controls and Windows Media Player. mpv's own controls always change the volume with the wheel.";

	public const string HideHeader = "Hide the controls while playing";

	public const string HideDescription = "The bars and the title go after a few seconds without the mouse or a key, and come back when you move the mouse. While paused they always stay. Off, they stay on screen.";

	public const string HideAfterHeader = "Hide them after";

	public const string HideAfterDescription = "How long the controls stay after you last move the mouse or press a key.";

	public const string CursorHeader = "Hide the mouse pointer with the controls";

	public const string CursorDescription = "Off, the pointer stays over the video when the controls go.";

	public const string StillWatchingHeader = "Ask \"Still watching?\"";

	public const string StillWatchingDescription = "After 3 episodes in a row or 2.5 hours with no key or click, playback pauses and asks. Off, it never asks.";

	/// <summary>"2 seconds" to "10 seconds" (<see cref="PlayerHabits.HideAfterChoices"/>).</summary>
	public static IReadOnlyList<HideAfterSecondsChoice> HideAfterChoices { get; } =
		[.. PlayerHabits.HideAfterChoices.Select(s => new HideAfterSecondsChoice(s, string.Create(CultureInfo.InvariantCulture, $"{s} seconds")))];

	/// <summary>What is kept (every habit on when a settings double knows nothing of them).</summary>
	private PlayerHabits Habits => settings.PlayerHabits ?? PlayerHabits.Default;

	public bool DoubleClickFullScreen
	{
		get => Habits.DoubleClickFullScreen;
		set => Keep(Habits with { DoubleClickFullScreen = value });
	}

	public bool ClickPauses
	{
		get => Habits.ClickPauses;
		set => Keep(Habits with { ClickPauses = value });
	}

	public bool WheelChangesVolume
	{
		get => settings.MouseWheelVolume;
		set
		{
			if (settings.MouseWheelVolume != value)
			{
				settings.MouseWheelVolume = value;
				OnPropertyChanged();
			}
		}
	}

	public bool HideControls
	{
		get => Habits.HideControls;
		set => Keep(Habits with { HideControls = value });
	}

	public HideAfterSecondsChoice SelectedHideAfter
	{
		get => HideAfterChoices.FirstOrDefault(c => c.Seconds == Habits.HideControlsAfterSeconds) ?? HideAfterChoices.First(c => c.Seconds == PlayerHabits.DefaultHideSeconds);
		set
		{
			if (value is not null)
			{
				Keep(Habits with { HideControlsAfterSeconds = value.Seconds });
			}
		}
	}

	public bool HideCursor
	{
		get => Habits.HideCursor;
		set => Keep(Habits with { HideCursor = value });
	}

	public bool StillWatching
	{
		get => Habits.StillWatching;
		set => Keep(Habits with { StillWatching = value });
	}

	private void Keep(PlayerHabits habits, [System.Runtime.CompilerServices.CallerMemberName] string? property = null)
	{
		if (habits == Habits)
		{
			return;
		}

		settings.PlayerHabits = habits;
		OnPropertyChanged(property);
	}
}
