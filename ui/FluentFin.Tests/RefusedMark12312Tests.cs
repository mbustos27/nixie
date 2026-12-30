using System.Collections;
using System.Reflection;
using FluentFin.UI.Core.Contracts.Services;
using FluentFin.Core;
using FluentFin.Services;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.23.12 (the review's H-5): a mark the server didn't take is told again to a page Back shows, but does not make it out of date
/// (Back read all of Home from a server that had just said it was busy).
/// </summary>
public sealed class RefusedMark12312Tests
{
	[Theory]
	[InlineData(true, 0)]
	[InlineData(false, 1)]
	public void AMark_MakesKeptPagesOutOfDate_OnlyWhenTheServerTookIt(bool failed, int counted)
	{
		var service = new NavigationService(Mock.Of<IPageService>());
		var before = Field<int>(service, "_userDataChanges");
		var told = Field<IList>(service, "_missed").Count;
		typeof(NavigationService).GetMethod("OnUserDataChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
			.Invoke(service, [null, new ItemUserDataChangedEventArgs(Guid.NewGuid(), new UserItemDataDto(), failed)]);

		Assert.Equal(before + counted, Field<int>(service, "_userDataChanges"));
		Assert.Equal(told + 1, Field<IList>(service, "_missed").Count); // told again either way
	}

	private static T Field<T>(NavigationService service, string name) =>
		(T)typeof(NavigationService).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service)!;
}
