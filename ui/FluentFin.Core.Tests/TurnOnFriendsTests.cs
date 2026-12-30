using System.Xml.Linq;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Sync;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.24 (friends): "Turn on Friends" in the invite screen is the Friends page's switch: the same call, the same words, and it shares nothing.</summary>
public sealed class TurnOnFriendsTests : IDisposable
{
	private readonly StatusWorld _w = new();

	public void Dispose() => _w.Dispose();

	private static (WatchTogetherSession Session, WatchFlow Flow, WatchTogetherViewModel Screen) Open(StatusPc pc, FriendsSwitch both)
	{
		var session = new WatchTogetherSession(null, timer: false);
		var flow = new WatchFlow(session, pc.Social, pc.Inbox);
		return (session, flow, new WatchTogetherViewModel(session, pc.Social, pc.Inbox, flow, both));
	}

	[Fact]
	public async Task The_button_turns_on_what_the_pages_switch_does_and_every_friend_stays_on_Nothing()
	{
		var (sam, bob) = await _w.Friends();
		var both = new FriendsSwitch(sam.Inbox, sam.Status);
		await both.SetAsync(false);
		Assert.Equal((false, false), (sam.Inbox.Enabled, sam.Status.Enabled));
		var (session, flow, screen) = Open(sam, both);
		using (session)
		using (flow)
		using (screen)
		{
			var page = sam.Page();
			Assert.Equal((true, page.SwitchLine, page.SwitchDetails), (screen.ShowInboxOff, screen.WhatInboxDoes, screen.FriendsDetails)); // the page's words, before anything is on
			page.Leave();
			screen.Prepare(bob.Me.Id, null);

			await screen.TurnOnInboxCommand.ExecuteAsync(null);
			Assert.Equal((true, true, true, false), (both.IsOn, sam.Inbox.Enabled, sam.Status.Enabled, both.StatusIsOff));
			Assert.Equal((false, "Bob", ""), (screen.ShowInboxOff, screen.InviteTo?.Label, screen.Notice));
			await FriendInboxLiveTests.Until(() => _w.Relay.Lets(sam.Me, bob.Me));
			await Task.Delay(300);
			Assert.Equal((ShareLevel.Nothing, false, 0, false), (sam.Status.ShareWith(bob.Me.Id), sam.Status.SharesAnything, _w.Relay.SlotsFrom(sam.Me), bob.Status.Of(sam.Me).Known));
		}
	}

	/// <summary>Choices from before count again, as with the page's switch, and the screen says it as the page does.</summary>
	[Fact]
	public async Task What_was_chosen_before_counts_again_and_is_said()
	{
		var (sam, bob) = await _w.Friends();
		var both = new FriendsSwitch(sam.Inbox, sam.Status);
		Assert.Null(await sam.Status.ShareAsync(sam.Inbox.Recipients().Single(), ShareLevel.Online));
		await both.SetAsync(false);
		var (session, flow, screen) = Open(sam, both);
		using (session)
		using (flow)
		using (screen)
		{
			await screen.TurnOnInboxCommand.ExecuteAsync(null);
			Assert.Equal((FriendsViewModel.SharedAgainText, ShareLevel.Online), (screen.Notice, sam.Status.ShareWith(bob.Me.Id)));
		}
	}

	/// <summary>1.25.1: another window has the inbox: that was said in place of what starts to be shared again. Both are said.</summary>
	[Fact]
	public async Task What_counts_again_is_said_beside_the_inboxs_problem()
	{
		var (sam, _) = await _w.Friends();
		Assert.Null(await sam.Status.ShareAsync(sam.Inbox.Recipients().Single(), ShareLevel.Online));
		var settings = new FriendInboxAppTests.Memory();
		var second = _w.Make("Sam", sam.Folder, settings);
		var both = new FriendsSwitch(second.Inbox, second.Status);
		var (session, flow, screen) = Open(second, both);
		using (session)
		using (flow)
		using (screen)
		{
			await screen.TurnOnInboxCommand.ExecuteAsync(null);
			Assert.Equal($"{Social.Inbox.FriendInbox.OtherWindowText} {FriendsSwitch.SharedAgainText}", screen.Notice);
		}
	}

	/// <summary>1.25.1: a new key starts the lists and the choices over too (FriendPresence.Build), and its note says so.</summary>
	[Fact]
	public void The_note_by_Make_a_new_key_names_all_that_goes() =>
		Assert.Contains("Your lists with friends and your choices of what each friend sees go too.", Social.Inbox.FriendInboxSettingsViewModel.NewKeyText, StringComparison.Ordinal);

	/// <summary>The switch in Settings said nothing, and its details that nobody sees a status until it is chosen.</summary>
	[Fact]
	public async Task Settings_says_what_was_chosen_before_counts_again()
	{
		var (sam, _) = await _w.Friends();
		var both = new FriendsSwitch(sam.Inbox, sam.Status);
		var settings = new FriendsSwitchViewModel(both, sam.Inbox);
		settings.Attach();
		await both.SetAsync(false);
		Assert.Equal(FriendsSwitch.DetailsText, settings.DetailsLine);
		settings.IsOn = true;
		Assert.Equal("", settings.Notice); // nothing was chosen, so nothing starts again
		await FriendInboxLiveTests.Until(() => sam.Inbox.Recipients().Count == 1);

		Assert.Null(await sam.Status.ShareAsync(sam.Inbox.Recipients().Single(), ShareLevel.Online));
		await both.SetAsync(false);
		Assert.Contains("sees it again each time Friends is turned on", settings.DetailsLine, StringComparison.Ordinal);
		Assert.DoesNotContain("Nobody sees your status", settings.DetailsLine, StringComparison.Ordinal);
		settings.IsOn = true;
		Assert.Equal((FriendsSwitch.SharedAgainText, true), (settings.Notice, settings.HasNotice));
		settings.IsOn = false;
		Assert.Equal("", settings.Notice);
		settings.Detach();
	}

	/// <summary>A yes to a friend's link with Friends off turns it on: what was chosen for the others before counts again, said before and after.</summary>
	[Fact]
	public async Task A_yes_to_a_friends_link_says_what_was_chosen_before_counts_again()
	{
		var (sam, bob) = await _w.Friends();
		var pat = _w.Make("Pat");
		await pat.Inbox.SetEnabledAsync(true);
		var both = new FriendsSwitch(sam.Inbox, sam.Status);
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Online));
		await both.SetAsync(false);

		var question = new Social.Inbox.AddFriendViewModel(sam.Inbox, both) { Question = sam.Inbox.Ask(pat.Link) };
		Assert.Equal((true, both.Details), (question.TurnsOn, question.TurnsOnDetails));
		Assert.Contains("sees it again each time Friends is turned on", question.TurnsOnDetails, StringComparison.Ordinal);
		Assert.True(await question.AddAsync());
		Assert.Equal("Added Pat. Once they add you too, you can send each other suggestions. " + FriendsSwitch.SharedAgainText, question.Done);
		Assert.Equal((true, false, ShareLevel.Online), (both.IsOn, both.StatusIsOff, sam.Status.ShareWith(bob.Me.Id)));
	}

	/// <summary>On 1.23 with only the inbox on: the screen has no button to press, and neither opening it nor inviting turns status on.</summary>
	[Fact]
	public async Task Someone_with_only_the_inbox_on_is_not_switched_by_the_screen()
	{
		var settings = new FriendInboxAppTests.Memory();
		settings.SaveSetting(SettingKeys.FriendInbox, true);
		settings.SaveSetting(SettingKeys.FriendStatus, false);
		var (sam, bob) = (_w.Make("Sam", settings: settings, turnStatusOn: false), _w.Make("Bob"));
		await sam.Inbox.StartAsync();
		Assert.True((await bob.Inbox.AcceptAsync(bob.Inbox.Ask(sam.Link))).Added);
		await FriendInboxLiveTests.Until(() => sam.Inbox.Book!.Asking().Count == 1);
		Assert.True((await sam.Inbox.AcceptAsync(sam.Inbox.Book!.Asking().Single())).Added);
		await FriendInboxLiveTests.Until(() => sam.Inbox.Recipients().Count == 1);

		var both = new FriendsSwitch(sam.Inbox, sam.Status);
		var (session, flow, screen) = Open(sam, both);
		using (session)
		using (flow)
		using (screen)
		{
			screen.Prepare(bob.Me.Id, null);
			Assert.Equal((false, "Bob"), (screen.ShowInboxOff, screen.InviteTo?.Label));
			await screen.InviteCommand.ExecuteAsync(null);
			await Task.Delay(200);
			Assert.Equal((true, false, true), (sam.Inbox.Enabled, settings.ReadSetting(SettingKeys.FriendStatus), both.StatusIsOff)); // the Friends page offers it, with its words
		}
	}

	/// <summary>The app gives the screen the one switch, and what it does stands above its button.</summary>
	[Fact]
	public void The_app_has_one_switch_and_the_words_come_before_the_button()
	{
		string Ui(string path) => File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, path));
		Assert.Contains("services.AddSingleton<FriendsSwitch>();", Ui("FluentFin.Plugins/Social/SocialPlugin.cs"));
		Assert.Contains("App.Make<Core.Social.WatchTogetherViewModel>()", Ui("FluentFin/Dialogs/DialogCommands.cs")); // made from the app's services: the switch comes with it
		Assert.DoesNotContain("inbox.SetEnabledAsync(true)", Ui("FluentFin.Core/Social/WatchTogetherViewModel.OneClick.cs"), StringComparison.OrdinalIgnoreCase);
		XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
		var panel = XDocument.Parse(Ui("FluentFin/Dialogs/Views/WatchTogetherDialog.xaml")).Descendants().Single(e => (string?)e.Attribute(x + "Name") == "InboxOffPanel");
		Assert.Equal(["InboxOffText", "WhatInboxDoesText", "FriendsDetails", "TurnOnInboxButton"], panel.Elements().Select(e => (string?)e.Attribute(x + "Name")));
	}
}
