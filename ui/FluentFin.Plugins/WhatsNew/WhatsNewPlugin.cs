using System;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using FluentFin.UI.Core.Contracts.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FluentFin.Plugins.WhatsNew;

/// <summary>Nixie 1.21: the release calendar's entry beside the Journal and Friends. Its page is the app's own (the themes' controls are there).</summary>
public sealed class WhatsNewPlugin : IPlugin
{
	public Guid Id { get; } = Guid.Parse("c1f3a5d0-6b27-4e8e-9a54-2d9b7f60e1a8");

	public void ConfigureServices(IServiceCollection services) => services.AddTransient<CalendarViewModel>();

	public void ConfigurePages(IPageRegistration pageRegistration)
	{
	}

	public void AddNavigationViewItem(INavigationViewServiceCore navigationViewService)
	{
		if (navigationViewService.Key is not null)
		{
			return;
		}

		navigationViewService.AddNavigationItem(new CustomNavigationViewItem
		{
			Key = typeof(CalendarViewModel).FullName!,
			Name = "Calendar",
			Glyph = "\uE8C0",
		});
	}
}
