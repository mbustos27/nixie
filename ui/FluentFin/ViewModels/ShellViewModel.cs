
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Contracts.Services;
using FluentFin.Contracts.ViewModels;
using FluentFin.Core;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using FluentFin.UI.Core.Contracts.Services;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Navigation;

namespace FluentFin.ViewModels;

public partial class ShellViewModel : ObservableObject, INavigationAware
{
	[ObservableProperty] public partial bool IsBackEnabled { get; set; }
	[ObservableProperty] public partial object? Selected { get; set; }

	public INavigationService NavigationService { get; }
	public INavigationViewService NavigationViewService { get; }
	public bool IsReportingVisible { get; } = SessionInfo.HasPlaybackReporting();

	private readonly MpvPrewarm _mpvPrewarm;
	private readonly ILogger<ShellViewModel> _logger;

	public ShellViewModel(INavigationService navigationService, INavigationViewService navigationViewService, MpvPrewarm mpvPrewarm, ILogger<ShellViewModel> logger)
	{
		NavigationService = navigationService;
		NavigationService.Navigated += OnNavigated;
		NavigationViewService = navigationViewService;
		_mpvPrewarm = mpvPrewarm;
		_logger = logger;
	}

	private void OnNavigated(object sender, NavigationEventArgs e)
	{
		IsBackEnabled = NavigationService.CanGoBack;
		var selectedItem = NavigationViewService.GetSelectedItem(e.SourcePageType);
		Selected = selectedItem;
		// Nixie 1.16 (optimization, memory): the mpv backend starts when the first item page is shown, not at Home
		if (IsItemPage(e.SourcePageType))
		{
			_mpvPrewarm.ItemPageOpened();
		}
	}

	/// <summary>The pages that show one title (movie, series, season, episode): Play is one click from them.</summary>
	internal static bool IsItemPage(Type? page) => page?.Name is { } name && name.EndsWith("Page", StringComparison.Ordinal)
		&& (name.EndsWith("MoviePage", StringComparison.Ordinal) || name.EndsWith("SeriesPage", StringComparison.Ordinal)
			|| name.EndsWith("SeasonPage", StringComparison.Ordinal) || name.EndsWith("EpisodePage", StringComparison.Ordinal)); // plain and themed (DriveInMoviePage, ...)

	public Task OnNavigatedTo(object parameter)
	{
		// fluentfin-mpv (startup-perf): signed in, the shell is up
		PerfLog.Startup(_logger, "shell ready");
		NavigationService.NavigateTo<HomeViewModel>(parameter);
		PerfLog.Startup(_logger, "home requested");
		// fluentfin-mpv (startup-perf): the mpv backend is started (and connected, with mpv's controls) in the background once an item page
		// is shown (Nixie 1.16: ItemPageOpened), so Play skips that; this only arms it
		_mpvPrewarm.SignedIn();
		return Task.CompletedTask;
	}

	/// <summary>fluentfin-mpv (startup-perf): the shell is left only by signing out (Log out, Switch user).</summary>
	public Task OnNavigatedFrom()
	{
		_mpvPrewarm.SignedOut();
		return Task.CompletedTask;
	}
}
