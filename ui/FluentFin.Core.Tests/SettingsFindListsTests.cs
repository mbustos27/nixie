using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23 (the settings pass's review, m1 and m4): which lists "Find a setting" opens and shuts, by what it does (the page's
/// filter, FluentFin\Controls\SettingsFindFilter, only does what this says; tools\ui-harness\offscreen\then-123-settings.ps1 drives it).
/// </summary>
public class SettingsFindListsTests
{
	// ---- m4: what the find opens and shuts by itself

	[Fact]
	public void AListIsFoundInside_ByARow_NotByItsOwnTitle_AndNotByALetterOrTwo()
	{
		const string own = "Made by Nixie collections · The kinds of collection Nixie makes";
		const string all = own + " · Spotlight · A director, actor or studio each week.";

		Assert.True(SettingsFind.FoundInside(SettingsFind.Words("spotlight"), own, all));
		Assert.True(SettingsFind.FoundInside(SettingsFind.Words("studio week"), own, all));
		Assert.False(SettingsFind.FoundInside(SettingsFind.Words("collections"), own, all)); // its own title: shown, left shut
		Assert.False(SettingsFind.FoundInside(SettingsFind.Words("trailers"), own, all)); // not in it at all
		Assert.False(SettingsFind.FoundInside(SettingsFind.Words("sp"), own, all)); // two letters are inside every list
		Assert.False(SettingsFind.FoundInside(SettingsFind.Words("s p"), own, all));
		Assert.True(SettingsFind.FoundInside(SettingsFind.Words("spo"), own, all));
		Assert.False(SettingsFind.FoundInside(SettingsFind.Words(""), own, all)); // an empty box opens nothing
	}

	[Fact]
	public void TheFindShutsOnlyTheListsItOpened_WhenTheWordsGoOrTheBoxIsEmptied()
	{
		var lists = new SettingsFindLists<string>();

		Assert.True(lists.Decide("collections", wanted: true, isOpen: false)); // found by a row: opened
		Assert.Null(lists.Decide("servers", wanted: true, isOpen: true)); // open already, by the person: left
		Assert.Null(lists.Decide("rules", wanted: false, isOpen: false));
		Assert.Null(lists.Decide("collections", wanted: true, isOpen: true)); // the next key: nothing to do

		// other words: the one it opened shuts, the person's stays
		Assert.False(lists.Decide("collections", wanted: false, isOpen: true));
		Assert.Null(lists.Decide("servers", wanted: false, isOpen: true));

		// found again, then the box emptied (Esc): only the find's own is shut
		Assert.True(lists.Decide("collections", wanted: true, isOpen: false));
		Assert.Equal(["collections"], lists.Emptied());
		Assert.Empty(lists.Emptied());
	}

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
