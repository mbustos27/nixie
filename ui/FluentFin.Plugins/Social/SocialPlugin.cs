using System;
using FluentFin.Core.Settings;
using FluentFin.Core.Services;
using FluentFin.Core.Contracts.Services;
using System.IO;
using FluentFin.Core;
using FluentFin.Core.Social;
using FluentFin.Plugins.Social.Views;
using FluentFin.UI.Core.Contracts.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FluentFin.Plugins.Social;

/// <summary>
/// Nixie 1.19 (social): the Friends page, in the same place the Journal is. Friends, suggestions and the person's key are one
/// file on this PC (<c>social.json</c>); nothing about them goes to a server.
/// </summary>
public sealed class SocialPlugin : IPlugin
{
	public Guid Id { get; } = Guid.Parse("5b0d2c7e-3f48-4a9b-8c61-d7e4a1f09b23");

	public void ConfigureServices(IServiceCollection services)
	{
		services.AddSingleton(sp => SocialStore.ForApp(sp.GetRequiredService<KnownFolders>().ApplicationData));
		services.AddTransient<FriendsViewModel>();
	}

	public void ConfigurePages(IPageRegistration pageRegistration) => pageRegistration.Configure<FriendsViewModel, FriendsPage>();

	public void AddNavigationViewItem(INavigationViewServiceCore navigationViewService)
	{
		if (navigationViewService.Key is not null)
		{
			return;
		}

		navigationViewService.AddNavigationItem(new CustomNavigationViewItem
		{
			Key = typeof(FriendsViewModel).FullName!,
			Name = "Friends",
			Glyph = "\uE716",
		});
	}
}
