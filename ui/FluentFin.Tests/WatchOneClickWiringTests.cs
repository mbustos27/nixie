using System.Text.RegularExpressions;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.23 (one-click invites): what the app's side must keep for the flow in Core (WatchFlowTests) to reach a person: the party has the friend
/// inbox's relay (1.21 and 1.22 built the relay's room and never gave it to the party, so it could not be used), the invite screen leads with Invite
/// and keeps the older ways whole under "Connect another way", a friend's invite has a card with named buttons, the player has its chip and Leave,
/// and each friend's row opens the screen for that friend.
/// </summary>
public sealed class WatchOneClickWiringTests
{
	private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([FlyleafEngineTests.RepoRoot, .. parts])).Replace("\r\n", "\n");

	private static string Dialog => Read("FluentFin", "Dialogs", "Views", "WatchTogetherDialog.xaml");

	private static string App => Read("FluentFin", "App.xaml.cs");

	/// <summary>The review's Minor 3: the line under the picker follows the inbox (another window has it; nobody added yet).</summary>
	[Fact]
	public void TheNoFriendsLine_FollowsTheInbox()
	{
		Assert.Contains("Text=\"{x:Bind ViewModel.NoFriendsText, Mode=OneWay}\"", Dialog);
	}

	/// <summary>The review's Minor 5: a Join that joined nothing leaves a card that still works.</summary>
	[Fact]
	public void ACardWhoseJoinFailed_HasItsButtonsBack()
	{
		var card = Read("FluentFin", "Controls", "WatchInviteCard.cs");
		Assert.Matches(@"ItemUserData\.Say\(error\);\s+join\.IsEnabled = notNow\.IsEnabled = true;", card);
	}

	/// <summary>1.23.12: an invite that went out closes the screen (the bar has the rest); one that didn't stays with its reason, and nothing else closes it.</summary>
	[Theory]
	[InlineData("IsInviting", false, true, "", true)]
	[InlineData("IsInviting", true, true, "", false)]
	[InlineData("IsInviting", false, false, "", false)]
	[InlineData("IsInviting", false, true, "The relay can't be reached.", false)]
	[InlineData("Status", false, true, "", false)]
	public void AnInviteThatWentOut_ClosesTheScreen(string changed, bool inviting, bool active, string notice, bool closes) =>
		Assert.Equal(closes, FluentFin.Dialogs.Views.WatchTogetherDialog.ClosesAfter(changed, inviting, active, notice));

	/// <summary>The review's Minor 7: the relay's paragraph is the one for this PC's Direct link setting.</summary>
	[Fact]
	public void TheRelayParagraph_FollowsTheSetting()
	{
		Assert.Contains("Text=\"{x:Bind ViewModel.RelayFacts, Mode=OneWay}\"", Dialog);
	}

	/// <summary>The review's M3: closing Nixie takes an invite back (and leaves a party) while the inbox can still carry the word.</summary>
	[Fact]
	public void ClosingNixie_TakesTheInviteBack_BeforeTheInboxIsClosed()
	{
		var (flow, inbox) = (App.IndexOf("await GetService<Core.Social.WatchFlow>().CloseAsync();", StringComparison.Ordinal), App.IndexOf("await GetService<Core.Social.Inbox.FriendInbox>().DisposeAsync();", StringComparison.Ordinal));
		Assert.True(flow > 0 && inbox > flow, "the flow's close, then the inbox's");
		// the merge with friend status: the invite is taken back first, then friends are told "offline", and the inbox, which carries both, closes last
		var presence = App.IndexOf("await GetService<Core.Social.Sync.FriendPresence>().DisposeAsync();", StringComparison.Ordinal);
		Assert.True(presence > flow && inbox > presence, "the flow's close, then friend status's goodbye, then the inbox's");
	}

	/// <summary>
	/// 1.23.1: standby has one handler, so its order is one thing: the party ends and the word goes out, then the inbox's
	/// connection is let go (two handlers ran the inbox's first, and the word never left).
	/// </summary>
	[Fact]
	public void Standby_HasOneHandler_ThatEndsThePartyBeforeTheInboxIsHeld()
	{
		// 1.23.2: heard through PowerEvents (subscribed on the window's thread it was never called: PowerEventsTests), once
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(App, @"PowerEvents\.Listen\("));
		Assert.Empty(System.Text.RegularExpressions.Regex.Matches(App, @"SystemEvents\.PowerModeChanged \+="));
		// the call that waits (Power), never the one that gives the handler back before the party has ended (PowerAsync)
		Assert.Contains("_ = flow.Power(mode == Microsoft.Win32.PowerModes.Suspend);", App);
		Assert.DoesNotContain("flow.PowerAsync(", App);
		Assert.DoesNotContain("FriendInbox.Sleep", App); // (the flow holds the inbox, after its word)
		var power = Read("FluentFin.Core", "Social", "WatchFlow.cs");
		power = power[power.IndexOf("public Task PowerAsync(bool sleeps)", StringComparison.Ordinal)..];
		var (leave, flush, hold) = (power.IndexOf("_session.Leave(SleepText)", StringComparison.Ordinal), power.IndexOf("FlushAsync(SleepWithin", StringComparison.Ordinal), power.IndexOf("_inbox.Hold(FriendInbox.Sleep, sleeps)", StringComparison.Ordinal));
		Assert.True(leave > 0 && flush > leave && hold > flush, "the party's end, the word sent, then the inbox held");
	}

	[Fact]
	public void TheParty_IsGivenTheFriendInboxsRelay_AndTheFlowFollowsThePlayerAndTheSignIn()
	{
		Assert.Matches(@"party\.Relay = Core\.Social\.Relay\.WatchRelay\.FromInbox\(", App);
		Assert.Matches(@"flow\.CanShow = \(\) => Services\.FriendLinks\.CanTell;", App); // never over a film or the sign-in screen
		Assert.Matches(@"flow\.Said \+= Core\.ItemUserData\.Say;", App);
		var follow = Regex.Match(App, @"Services\.FriendLinks\.Follow\(\(\) =>\s*\{(?<body>[^}]*)\}\);", RegexOptions.Singleline);
		Assert.True(follow.Success, "what is looked at when the player closes or somebody signs in");
		Assert.Contains("inbox.SayWhoAsks();", follow.Groups["body"].Value);
		Assert.Contains("watchFlow.Look();", follow.Groups["body"].Value);
		Assert.Matches(@"Controls\.WatchInviteCard\.Listen\(watchFlow, Dialogs\);", App);
	}

	[Fact]
	public void TheRelay_IsOnOnlyWhileTheFriendInboxIs()
	{
		var relay = Read("FluentFin.Core", "Social", "Relay", "WatchRelay.cs");
		Assert.Matches(@"FromInbox\(FriendInbox inbox,[^)]*\) =>\s*new\(\(\) => inbox\.Enabled && ", relay);
		Assert.Contains("() => inbox.RelayAddress, () => inbox.Me)", relay); // the address by its own name: "Relay" on the inbox is another branch's client
		Assert.Contains("public Uri? RelayAddress =>", Read("FluentFin.Core", "Social", "Inbox", "FriendInbox.cs"));
	}

	[Fact]
	public void TheScreen_LeadsWithInvite_AndKeepsTheOlderWaysWholeUnderConnectAnotherWay()
	{
		var xaml = Dialog;
		var open = xaml.LastIndexOf("<Expander", xaml.IndexOf("x:Name=\"AdvancedExpander\"", StringComparison.Ordinal), StringComparison.Ordinal);
		var close = xaml.IndexOf("</Expander>", open, StringComparison.Ordinal);
		Assert.True(open > 0 && close > open, "the expander");
		var (first, advanced, after) = (xaml[..open], xaml[open..close], xaml[close..]);
		Assert.Matches(@"Header=""Connect another way""\s+IsExpanded=""\{x:Bind ViewModel\.AdvancedOpen, Mode=TwoWay\}""", advanced);
		// and it is not offered during a party started with a friend's name: no code of that party is anybody's to handle
		Assert.Matches(@"IsExpanded=""[^""]+""\s+Visibility=""\{x:Bind c:Converters\.BooleanToVisibility\(ViewModel\.ShowAdvanced\), Mode=OneWay\}"">", advanced);

		// one-click: before the expander, each with its Narrator name
		foreach (var (name, says) in new[] { ("InviteButton", "ViewModel.InviteName"), ("JoinInviteButton", "ViewModel.JoinInviteName"), ("NotNowButton", "ViewModel.NotNowName") })
		{
			Assert.Matches($@"x:Name=""{name}""[^>]*AutomationProperties\.Name=""\{{x:Bind {Regex.Escape(says)}, Mode=OneWay\}}""", first);
		}

		foreach (var name in new[] { "StatusText", "RouteText", "PendingText", "InviteToBox", "TurnOnInboxButton", "WhatInboxDoesText", "FriendsDetailsText", "NoFriendsText", "RelayFactsText", "NoticeText", "LeaveButton" })
		{
			Assert.Contains($"x:Name=\"{name}\"", first); // Leave and the notice are never folded away
		}

		Assert.Matches(@"x:Name=""InviteToBox""[^>]*AutomationProperties\.Name=""Friend to watch with""", first);
		Assert.Matches(@"x:Name=""PendingText""\s+AutomationProperties\.LiveSetting=""Assertive""", first); // Narrator hears an invite that arrives while the screen is open

		// nothing a person must copy, paste or type there, and no router words: the words of the first part
		var words = string.Join(" | ", Regex.Matches(first, @"(?:Text|Content|Header|PlaceholderText|AutomationProperties\.Name)=""(?<w>[^{""][^""]*)""").Select(m => m.Groups["w"].Value));
		Assert.DoesNotMatch(@"(?i)\bport\b|address|paste|copy|code|STUN|router|\bIP\b", words);
		Assert.DoesNotContain("<TextBox", first);

		// the older ways: every control they had, inside, by the names the 1.20 and 1.21 harness steps use
		foreach (var name in new[] { "AddressBox", "PortBox", "CreateInviteButton", "CreateDirectInviteButton", "InviteBox", "CopyInviteButton", "AnswerBox", "ConnectButton", "AnswerOutBox", "CopyAnswerButton", "SendToBox", "SendToFriendButton", "FromInboxText", "JoinBox", "JoinButton", "JoinAnywayButton", "CancelJoinButton", "WarningText" })
		{
			Assert.Contains($"x:Name=\"{name}\"", advanced);
			Assert.DoesNotContain($"x:Name=\"{name}\"", first);
		}

		Assert.DoesNotContain("x:Name=", after);

		// 1.23 (the security review's S1): an invite that names a typed address says where it connects, above the box and its Join; Narrator
		// is told when the line comes, and Join's own help text is the same line, so it is read on the button too
		var line = advanced.IndexOf("x:Name=\"JoinAddressText\"", StringComparison.Ordinal);
		Assert.InRange(line, 0, advanced.IndexOf("x:Name=\"JoinBox\"", StringComparison.Ordinal));
		Assert.Matches(@"x:Name=""JoinAddressText""\s+AutomationProperties\.LiveSetting=""Assertive""\s+uic:Live\.Says=""True""\s+Text=""\{x:Bind ViewModel\.JoinAddress, Mode=OneWay\}""\s+TextWrapping=""WrapWholeWords""\s+Visibility=""\{x:Bind c:Converters\.BooleanToVisibility\(ViewModel\.HasJoinAddress\), Mode=OneWay\}""", advanced);
		Assert.Matches(@"x:Name=""JoinButton""[^>]*AutomationProperties\.HelpText=""\{x:Bind ViewModel\.JoinAddress, Mode=OneWay\}""", advanced);
	}

	[Fact]
	public void JoinOnTheScreen_ClosesIt_OnWhicheverModelItIsGiven()
	{
		var code = Read("FluentFin", "Dialogs", "Views", "WatchTogetherDialog.xaml.cs");
		var setter = Regex.Match(code, @"public WatchTogetherViewModel\? ViewModel\s*\{.*?set\s*\{(?<body>.*?)\n\t\t\}\n\t\}", RegexOptions.Singleline);
		Assert.True(setter.Success);
		Assert.Contains("value.Close = Hide;", setter.Groups["body"].Value);
		Assert.Contains("model.Close = null;", code); // a closed screen is never hidden again by a late Join
		Assert.Contains("Closed += (_, _) => LetGo(_viewModel);", code);
	}

	/// <summary>
	/// 1.23 (the memory review, M1 and m1): every opening of Watch together kept the whole screen until Nixie closed. The screen made
	/// a view model of its own, the service gave it a second, and the first kept its Post and Close (which hold the screen), while
	/// the app's container kept that first one, a disposable it had made, until exit. The screen makes none; a model replaced or
	/// closed holds nothing of it; the one shown is made outside the container and disposed whatever the show does. Counted on
	/// screen by the watch123 job (at most 1 screen and 1 view model alive after its openings).
	/// </summary>
	[Fact]
	public void TheWatchTogetherScreen_IsLetGo_AfterEveryOpening()
	{
		var code = Read("FluentFin", "Dialogs", "Views", "WatchTogetherDialog.xaml.cs");
		Assert.DoesNotContain("GetService<WatchTogetherViewModel>", code);
		Assert.Contains("private WatchTogetherViewModel? _viewModel;", code);
		var letGo = code[code.IndexOf("private void LetGo(WatchTogetherViewModel? model)", StringComparison.Ordinal)..];
		letGo = letGo[..letGo.IndexOf("\n\t}", StringComparison.Ordinal)];
		Assert.Contains("model.Post = null;", letGo);
		Assert.Contains("model.Close = null;", letGo);
		Assert.Contains("model.Dispose();", letGo);
		Assert.Contains("LetGo(_viewModel);", Regex.Match(code, @"public WatchTogetherViewModel\? ViewModel\s*\{.*?set\s*\{(?<body>.*?)\n\t\t\}\n\t\}", RegexOptions.Singleline).Groups["body"].Value);

		var commands = Read("FluentFin", "Dialogs", "DialogCommands.cs");
		Assert.Contains("var vm = App.Make<Core.Social.WatchTogetherViewModel>();", commands);
		Assert.DoesNotContain("App.GetService<Core.Social.WatchTogetherViewModel>()", commands);
		Assert.Contains("ActivatorUtilities.CreateInstance<T>(", App);
		Assert.Matches(@"finally\s*\{\s*vm\.Dispose\(\);[^\n]*\n\s*chrome\.PropertyChanged -= OnChrome;", commands);

		// the service's two shows dispose in a finally (DialogShow), never only after a show that returned
		var service = Read("FluentFin", "Services", "ContentDialogService.cs");
		Assert.Equal(2, Regex.Matches(service, @"return await DialogShow\.ThenDispose\(viewModel, async \(\) => await dialog\.ShowAsync\(\)\);").Count);
		Assert.DoesNotContain("d.Dispose();", service);
	}

	/// <summary>
	/// 1.23 (the security review's S3): a temporary diary of what scrolls and has the keyboard was written into the Settings page while a
	/// bug was traced, to a file an environment variable named. Nothing like it ships: neither of its marks is in the app's code.
	/// </summary>
	[Fact]
	public void NoTemporaryDiagnostics_AreInTheAppsCode()
	{
		var marks = new[] { "TEMP" + "-DIAG", "NIXIE_SP" + "_DIAG" };
		var found = new List<string>();
		foreach (var project in new[] { "FluentFin", "FluentFin.Core", "FluentFin.Plugins", "FluentFin.UI.Core" })
		{
			var root = Path.Combine(FlyleafEngineTests.RepoRoot, project);
			if (!Directory.Exists(root))
			{
				continue;
			}

			foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal)))
			{
				var relative = Path.GetRelativePath(root, file);
				if (relative.StartsWith("bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal) || relative.StartsWith("obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
				{
					continue;
				}

				var text = File.ReadAllText(file);
				found.AddRange(marks.Where(m => text.Contains(m, StringComparison.Ordinal)).Select(m => $"{project}: {relative}: {m}"));
			}
		}

		Assert.Empty(found);
		Assert.True(Directory.Exists(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Views")), "the scan read the app's code");
	}

	/// <summary>m1: WinUI shows one dialog at a time and throws for a second: the view model is disposed all the same.</summary>
	[Fact]
	public async Task ADialogThatCannotOpen_StillDisposesItsViewModel()
	{
		var model = new Disposed();
		await Assert.ThrowsAsync<InvalidOperationException>(() => FluentFin.Services.DialogShow.ThenDispose<int>(model, () => throw new InvalidOperationException("another dialog is open")));
		Assert.Equal(1, model.Times);

		var shown = new Disposed();
		Assert.Equal(7, await FluentFin.Services.DialogShow.ThenDispose(shown, () => Task.FromResult(7)));
		Assert.Equal(1, shown.Times);
		Assert.Equal(3, await FluentFin.Services.DialogShow.ThenDispose(new object(), () => Task.FromResult(3))); // nothing to dispose
	}

	private sealed class Disposed : IDisposable
	{
		public int Times { get; private set; }

		public void Dispose() => Times++;
	}

	/// <summary>m4: a Friends page replaced before it was shown gets no Unloaded: its view model starts listening from Loaded only.</summary>
	[Fact]
	public void TheFriendsPage_StartsListening_FromItsLoaded()
	{
		var page = Read("FluentFin.Plugins", "Social", "Views", "FriendsPage.xaml.cs");
		var ctor = page[page.IndexOf("public FriendsPage()", StringComparison.Ordinal)..];
		ctor = ctor[..ctor.IndexOf("\n\t}", StringComparison.Ordinal)];
		Assert.Contains("Loaded += (_, _) => ViewModel.Load();", ctor);
		Assert.DoesNotContain("\n\t\tViewModel.Load();", ctor);
		Assert.Contains("Unloaded += (_, _) => ViewModel.Leave();", ctor);
	}

	[Fact]
	public void TheInviteCard_IsAWindowNotice_ReachedByTheDpad_ThatNoUndoKeyAnswers()
	{
		var card = Read("FluentFin", "Controls", "WatchInviteCard.cs");
		Assert.Matches(@"UndoNotices\.Shared\.Show\(s_owner, card, null, \(\) => join\.Focus\(FocusState\.Keyboard\), reachable: true\);", card);
		Assert.Contains("AutomationProperties.SetName(join, pending.JoinName);", card);
		Assert.Contains("AutomationProperties.SetName(notNow, pending.NotNowName);", card);
		Assert.Contains("NoticeFocus.OnKeyDown(e, ownKeys: true, join, notNow)", card); // Left and Right between them, Up, B or Esc back
		Assert.Contains("RaiseNotificationEvent(", card); // Narrator hears it as it appears, the focus stays where it was
		Assert.Contains("Tag = UndoToast.NoticeTag", card); // not a menu: a page's arrival does not wait it out
		Assert.Contains("pending is not null && !screenOpen", card); // the invite screen has the same Join: never two at once
		// Join is pressed, never run by the card showing
		var joins = Regex.Matches(card, @"flow\.JoinAsync\(");
		Assert.Single(joins);
		Assert.Matches(@"join\.Click \+= async \(_, _\) =>\s*\{[^}]*flow\.JoinAsync\(pending\)", card);
	}

	/// <summary>
	/// The merge with the friend cards: Not now pressed by keyboard with the Friends page open left the keyboard at the top of the page (the notices' own
	/// way back knows only Home's rows). The card notes what had the keyboard before it, by any way in, and gives it back when it goes.
	/// </summary>
	[Fact]
	public void TheCard_GivesTheKeyboardBack_ToWhereItCameFrom_OnAnyPage()
	{
		var card = Read("FluentFin", "Controls", "WatchInviteCard.cs");
		Assert.Matches(@"card\.GettingFocus \+= \(_, e\) =>\s*\{\s*if \(e\.OldFocusedElement is Control from && !NoticeFocus\.IsWithin\(from, card\)\)\s*\{\s*s_from = from;", card);
		Assert.Matches(@"if \(focusWithin && !NoticeFocus\.Back\(\) && from is \{ XamlRoot: not null, IsLoaded: true, Visibility: Visibility\.Visible \}\)\s*\{\s*from\.Focus\(FocusState\.Programmatic\);", card);
		// a press disables both buttons, which moves the focus off the card before it closes: whether the keyboard was on it is read first
		Assert.Equal(2, Regex.Matches(card, @"s_pressedByKey = HasKeyboard\(card\);\s*join\.IsEnabled = notNow\.IsEnabled = false;").Count);
	}

	/// <summary>The second review's N5: a card's buttons answer the invite the card showed, never the one that is in front by the time of the press.</summary>
	[Fact]
	public void ACardsButtons_AnswerItsOwnInvite()
	{
		var card = Read("FluentFin", "Controls", "WatchInviteCard.cs");
		Assert.Matches(@"join\.Click \+= async \(_, _\) =>\s*\{[^}]*flow\.JoinAsync\(pending\)", card);
		Assert.Matches(@"notNow\.Click \+= \(_, _\) =>\s*\{[^}]*flow\.NotNow\(pending\);", card);
		Assert.DoesNotContain("flow.JoinAsync()", card);
		Assert.DoesNotContain("flow.NotNow()", card);
		Assert.Contains("shown.Invite == pending.Invite", card); // a friend's newer invite is a new card, not new buttons under an old one

		var screen = Read("FluentFin.Core", "Social", "WatchTogetherViewModel.OneClick.cs");
		Assert.Contains("await _flow.JoinAsync(card);", screen);
		Assert.Contains("_flow?.NotNow(card);", screen);
		Assert.DoesNotContain("JoinAsync()", screen);
		Assert.DoesNotContain("NotNow()", screen.Replace("private void NotNow()", "")); // no call without the card
	}

	[Fact]
	public void ThePlayer_HasTheChipAndLeave_InTheTopBar()
	{
		var xaml = Read("FluentFin", "Controls", "MpvPlayerControls.xaml");
		var top = Regex.Match(xaml, @"x:Name=""TopBar"".*?<!--  the wheel's volume", RegexOptions.Singleline);
		Assert.True(top.Success);
		var bar = top.Value;
		Assert.Matches(@"x:Name=""WatchChip""\s+Grid\.Column=""1""", bar);
		Assert.Matches(@"x:Name=""WatchChip""[^>]*Visibility=""\{x:Bind VisibleIfText\(Controls\.WatchChip\), Mode=OneWay\}""", bar);
		Assert.Matches(@"x:Name=""WatchChipText""[^>]*Text=""\{x:Bind Controls\.WatchChip, Mode=OneWay\}""[^>]*TextTrimming=""CharacterEllipsis""", bar);
		// as every control of the bars: a click leaves the keyboard on the player
		Assert.Matches(@"x:Name=""LeaveWatchButton""[^>]*AllowFocusOnInteraction=""False""[^>]*AutomationProperties\.Name=""Leave the watch party""[^>]*Click=""OnLeaveWatchClick""", bar);
		Assert.Contains("private void OnLeaveWatchClick(object sender, RoutedEventArgs e) => Controls?.LeaveWatch?.Invoke();", Read("FluentFin", "Controls", "MpvPlayerControls.xaml.cs"));

		var page = Read("FluentFin", "ViewModels", "VideoPlayerViewModel.Watch.cs");
		Assert.Contains("controls.LeaveWatch = () => session.Leave(null);", page); // the party ends, the film goes on
		Assert.Contains("bar.WatchChip = text;", page);
		Assert.Matches(@"private void StopWatch\(\)\s*\{[^}]*WatchTogetherViewModel\.Playing = null;", page);
	}

	[Fact]
	public void EachFriendsRow_OpensTheScreenForThatFriend_AndATitlesMenuNamesTheTitle()
	{
		var xaml = Read("FluentFin.Plugins", "Social", "Views", "FriendsPage.xaml");
		var actions = Regex.Match(xaml, @"x:Name=""FriendActions"".*?</StackPanel>", RegexOptions.Singleline);
		Assert.True(actions.Success, "the row's buttons");
		Assert.Matches(@"AutomationProperties\.Name=""\{x:Bind social:WatchFlow\.WatchWithName\(Name\)\}""\s+Click=""OnWatchWith""\s+Content=""Watch together""\s+IsEnabled=""\{x:Bind CanWatch, Mode=OneWay\}""\s+Style=""\{x:Bind local:FriendLook\.Button\(IsLead\), Mode=OneWay\}""\s+Tag=""\{x:Bind Id\}""", actions.Value); // no second invite while a party is on
		// the merge with the friend cards: Remove is in the card's "..." menu, and "..." stays the last button of the row
		var (watch, more) = (actions.Value.IndexOf("Click=\"OnWatchWith\"", StringComparison.Ordinal), actions.Value.IndexOf("Click=\"OnFriendMenu\"", StringComparison.Ordinal));
		Assert.True(watch > 0 && more > watch, "Watch together, then the card's menu");
		Assert.Contains("WatchTogetherViewModel.ShowFor?.Invoke((sender as FrameworkElement)?.Tag as string, null)", Read("FluentFin.Plugins", "Social", "Views", "FriendsPage.xaml.cs"));

		Assert.Contains("WatchTogetherViewModel.ShowFor?.Invoke(null, dto)", Read("FluentFin", "Converters", "JellyfinFlyoutConverter.cs"));
		var commands = Read("FluentFin", "Dialogs", "DialogCommands.cs");
		Assert.Contains("vm.Prepare(friendId, TitleOf(title));", commands);
		Assert.Matches(@"if \(_watchOpen\)\s*\{\s*return;", commands); // a held W, a double click: one screen
	}
}
