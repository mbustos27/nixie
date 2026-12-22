using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.21: Settings &gt; Playback's connection-speed check (Controls\PlayerQualitySettingsPanel): measures the link to the server in use on
/// a press and shows the rate with a suggested quality. The suggestion changes nothing until the user says where to use it: at home or away.
/// </summary>
public sealed partial class ConnectionSpeedViewModel : ObservableObject
{
	private readonly PlayerQualitySettings quality;
	private readonly Func<IConnectionProbe?> probe;

	// (both live as long as Settings' panel)
	public ConnectionSpeedViewModel(PlayerQualitySettings quality, Func<IConnectionProbe?> probe)
	{
		(this.quality, this.probe) = (quality, probe);
		quality.PropertyChanged += (_, e) =>
		{
			// a quality picked in its own box: the result says what it suggests again, and can be used again
			if (Suggested is { } choice && e.PropertyName is nameof(PlayerQualitySettings.SelectedHome) or nameof(PlayerQualitySettings.SelectedAway))
			{
				Suggest(choice);
				ResultDetail = _suggestion;
			}
		};
	}

	private string _suggestion = "";

	public const string Header = "Connection speed";

	public const string Description = "Measures the connection to the server for up to 12 seconds and suggests a quality. It reads up to about 55 MB. Nothing changes until you choose.";

	private CancellationTokenSource? _running;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ButtonText))]
	public partial bool IsChecking { get; private set; }

	/// <summary>There is something to show under the button: a result, or why there is none.</summary>
	[ObservableProperty]
	public partial bool HasResult { get; private set; }

	/// <summary>"About 42.5 Mbps".</summary>
	[ObservableProperty]
	public partial string ResultTitle { get; private set; } = "";

	[ObservableProperty]
	public partial string ResultDetail { get; private set; } = "";

	/// <summary>The quality suggested; null with no result.</summary>
	[ObservableProperty]
	public partial QualitySettingChoice? Suggested { get; private set; }

	/// <summary>The suggestion isn't the quality at home already.</summary>
	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(UseAtHomeCommand))]
	public partial bool CanUseAtHome { get; private set; }

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(UseAwayCommand))]
	public partial bool CanUseAway { get; private set; }

	/// <summary>A quality is suggested: the two buttons show.</summary>
	public bool HasSuggestion => Suggested is not null;

	public string ButtonText => IsChecking ? "Cancel" : "Check speed";

	partial void OnSuggestedChanged(QualitySettingChoice? value) => OnPropertyChanged(nameof(HasSuggestion));

	/// <summary>Check speed, or Cancel while it runs.</summary>
	[RelayCommand(AllowConcurrentExecutions = true)]
	private async Task Check()
	{
		if (IsChecking)
		{
			Stop();
			return;
		}

		using var running = new CancellationTokenSource();
		_running = running;
		IsChecking = true;
		HasResult = false;
		Suggest(null);
		try
		{
			var source = probe();
			var result = source is null ? null : await ConnectionProbe.MeasureAsync(source, running.Token);
			if (!running.IsCancellationRequested)
			{
				Show(result, source?.CanReadLow == true);
			}
		}
		catch (OperationCanceledException)
		{
			// stopped by the user, or the page was left
		}
		catch (Exception)
		{
			Show(null);
		}
		finally
		{
			_running = null;
			IsChecking = false;
		}
	}

	/// <summary>Stops a check under way (Cancel; the page left: a check nobody sees goes on for nobody).</summary>
	public void Stop() => _running?.Cancel();

	internal void Show(ConnectionSpeedResult? result, bool canReadLow = false)
	{
		if (result is not { BitsPerSecond: > 0 })
		{
			Suggest(null);
			ResultTitle = "Couldn't measure the connection";
			ResultDetail = "Check this PC's connection, open Home once so its titles load, then try again.";
			HasResult = true;
			return;
		}

		Suggest(PlayerQualitySettings.Find(result.Suggested));
		ResultTitle = $"About {result.Label}";
		ResultDetail = _suggestion = (result.Suggested.IsOriginal ? "Fast enough for every quality. Suggested: Original." : $"Suggested: {Suggested!.Name}.") + " Choose where to use it."
			+ (canReadLow && !result.Suggested.IsOriginal ? " Measured with small pictures, so a fast connection can be faster than this." : "");
		HasResult = true;
	}

	private void Suggest(QualitySettingChoice? choice)
	{
		Suggested = choice;
		CanUseAtHome = choice is not null && quality.SelectedHome != choice;
		CanUseAway = choice is not null && quality.SelectedAway != choice;
	}

	[RelayCommand(CanExecute = nameof(CanUseAtHome))]
	private void UseAtHome()
	{
		if (Suggested is { } choice)
		{
			quality.SelectedHome = choice;
			Suggest(choice);
			ResultDetail = $"{PlayerQualitySettings.HomeHeader} is now {choice.Name}.";
		}
	}

	[RelayCommand(CanExecute = nameof(CanUseAway))]
	private void UseAway()
	{
		if (Suggested is { } choice)
		{
			quality.SelectedAway = choice;
			Suggest(choice);
			ResultDetail = $"{PlayerQualitySettings.AwayHeader} is now {choice.Name}.";
		}
	}
}
