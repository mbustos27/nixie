using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23 (the settings pass's review, m1 and m4): which lists "Find a setting" opens and shuts, by what it does (the page's
/// filter, FluentFin\Controls\SettingsFindFilter, only does what this says; tools\ui-harness\offscreen\then-123-settings.ps1 drives it).
/// </summary>
public class SettingsFindListsTests
{
	// ---- m1: the person's own hand wins

	[Fact]
	public void AListThePersonShut_IsNotOpenedAgain_WhileTheWordsStay()
	{
		var lists = new SettingsFindLists<string>();
		Assert.True(lists.Decide("collections", wanted: true, isOpen: false)); // the find opens it

		lists.PersonShut("collections");

		Assert.Null(lists.Decide("collections", wanted: true, isOpen: false)); // the next key: left shut
		Assert.Null(lists.Decide("collections", wanted: true, isOpen: false));
		Assert.Empty(lists.Emptied());
		Assert.True(lists.Decide("collections", wanted: true, isOpen: false)); // a new find, after the box was emptied: opened again
	}

	[Fact]
	public void AListThePersonOpenedAgain_IsNotShut_WhenTheBoxIsEmptied()
	{
		var lists = new SettingsFindLists<string>();
		Assert.True(lists.Decide("collections", wanted: true, isOpen: false));
		lists.PersonShut("collections");

		// they open it again themselves: it is theirs
		Assert.Null(lists.Decide("collections", wanted: true, isOpen: true));
		Assert.Null(lists.Decide("collections", wanted: false, isOpen: true)); // other words: not shut either
		Assert.Empty(lists.Emptied());
	}

	[Fact]
	public void AListShutWithNoWordsInTheBox_IsOpenedByTheNextFind()
	{
		var lists = new SettingsFindLists<string>();

		lists.PersonShut("collections"); // an ordinary shut, nothing typed

		Assert.True(lists.Decide("collections", wanted: true, isOpen: false));
	}
}
