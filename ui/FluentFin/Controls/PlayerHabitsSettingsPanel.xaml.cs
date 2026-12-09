using FluentFin.Core.Settings;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Controls;

/// <summary>Nixie 1.13 habits: Settings &gt; Playback's "In the player" switches (PlayerHabitsSettingsPanel.xaml).</summary>
public sealed partial class PlayerHabitsSettingsPanel : UserControl
{
	public PlayerHabitsSettingsPanel()
	{
		InitializeComponent();
	}

	public PlayerHabitsSettings Habits { get; } = new(App.GetService<ISettings>());
}
