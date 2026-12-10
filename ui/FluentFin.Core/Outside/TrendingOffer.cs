using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Outside;

/// <summary>
/// Nixie 1.13 (clear; the owner: nothing hidden in Settings): the Collections page's offer of the trending rows, where they would
/// show, while neither Trakt nor TMDb trending is on. One click per source is the explicit yes (the card says what is sent first);
/// TMDb trending with no key in this copy opens the token field right there, and Save turns it on. The X closes it for good;
/// Settings &gt; Look up lists online keeps both switches.
/// </summary>
public sealed partial class TrendingOffer : ObservableObject
{
	public static string Title { get; } = "Trending rows";

	public static string Message { get; } =
		"Nixie can read Trakt's and TMDb's public trending lists and match them to the server's titles on this PC. A request names Nixie and "
		+ "its version; your account, the server and what you watch are never sent. Like any web request, Trakt and TMDb see this PC's internet address. "
		+ "Settings has both switches too.";

	public static string TraktText { get; } = "Turn on Trakt";

	public static string TmdbText { get; } = "Turn on TMDb trending";

	public static string SaveText { get; } = "Save and turn on";

	private readonly ILocalSettingsService _settings;

	public TrendingOffer(TrendingSourcesSettingsViewModel trending, ILocalSettingsService settings)
	{
		Trending = trending;
		_settings = settings;
		trending.Trakt.PropertyChanged += (_, _) => Changed();
		trending.TmdbTrending.PropertyChanged += (_, _) => Changed();
	}

	/// <summary>The same switches and token field as Settings' (their words, their checks).</summary>
	public TrendingSourcesSettingsViewModel Trending { get; }

	/// <summary>Shown: not closed (<see cref="Hints.OnceHints.TrendingOffer"/>; a harness run has none), and neither source on.</summary>
	public bool IsShown => Hints.OnceHints.MayOffer(_settings, Hints.OnceHints.TrendingOffer) && !Trending.Trakt.IsOn && !Trending.TmdbTrending.IsOn;

	/// <summary>Trakt's button: only in a copy built with Trakt's app registration (else Settings says "Not available").</summary>
	public bool CanTurnOnTrakt => Trending.Trakt.IsAvailable;

	/// <summary>TMDb trending needs a token this copy hasn't got: its button opened the token field.</summary>
	[ObservableProperty]
	public partial bool ShowsToken { get; private set; }

	[RelayCommand]
	public void TurnOnTrakt()
	{
		Trending.Trakt.IsOn = true;
		Changed();
	}

	[RelayCommand]
	public void TurnOnTmdb()
	{
		if (Trending.TmdbTrending.IsAvailable)
		{
			Trending.TmdbTrending.IsOn = true;
		}
		else
		{
			ShowsToken = true;
		}

		Changed();
	}

	/// <summary>The pasted token kept (Settings' Save, its checks and words), then TMDb trending on; a token refused turns nothing on.</summary>
	[RelayCommand]
	public void SaveTokenAndTurnOn()
	{
		Trending.SaveToken();
		if (Trending.TmdbTrending.IsAvailable)
		{
			Trending.TmdbTrending.IsOn = true;
			ShowsToken = false;
		}

		Changed();
	}

	/// <summary>The X: closed for good, nothing turned on.</summary>
	[RelayCommand]
	public void Close()
	{
		Hints.OnceHints.Seen(_settings, Hints.OnceHints.TrendingOffer);
		ShowsToken = false;
		Changed();
	}

	private void Changed()
	{
		OnPropertyChanged(nameof(IsShown));
		OnPropertyChanged(nameof(CanTurnOnTrakt));
	}
}
