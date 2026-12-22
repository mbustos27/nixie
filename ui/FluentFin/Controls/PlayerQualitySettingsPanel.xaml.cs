using System.ComponentModel;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Controls;

/// <summary>
/// 1.6 player: Settings &gt; Playback's quality cards and the Playback stats switch (PlayerQualitySettingsPanel.xaml), and since 1.21 the
/// connection-speed check, whose suggestion goes to one of those cards when the user says so.
/// </summary>
public sealed partial class PlayerQualitySettingsPanel : UserControl
{
	public PlayerQualitySettingsPanel()
	{
		Speed = new ConnectionSpeedViewModel(Settings, () => ConnectionProbe.Of(App.GetService<IJellyfinClient>()));
		InitializeComponent();
		Loaded += (_, _) =>
		{
			Speed.PropertyChanged -= OnSpeedChanged;
			Speed.PropertyChanged += OnSpeedChanged;
		};
		Unloaded += (_, _) =>
		{
			Speed.PropertyChanged -= OnSpeedChanged;
			Speed.Stop(); // a check nobody sees goes on for nobody
		};
	}

	public PlayerQualitySettings Settings { get; } = new(App.GetService<ISettings>());

	public ConnectionSpeedViewModel Speed { get; }

	// Narrator hears the result as it shows
	private void OnSpeedChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(ConnectionSpeedViewModel.HasResult) && Speed.HasResult)
		{
			var peer = FrameworkElementAutomationPeer.FromElement(SpeedCheckButton) ?? FrameworkElementAutomationPeer.CreatePeerForElement(SpeedCheckButton);
			peer?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent,
				$"{Speed.ResultTitle}. {Speed.ResultDetail}", "NixieSpeedCheck");
		}
	}
}
