using FluentFin.Core.Outside;

namespace FluentFin.Core.Tests.Outside;

/// <summary>
/// 1.7: PRIVACY.md says what the code does (the review of 2026-11-21: it named About for the update switch, left out the
/// installer download and Jellyseerr, and gave Wikidata "about a week" where the code keeps 60 days). The ages come from the
/// sources' own rules, so a change there fails here until the policy follows.
/// </summary>
public sealed class PrivacyPolicyTests
{
	private static string Policy => File.ReadAllText(Path.Combine(Path.GetDirectoryName(HomeAndLibraryXamlTests.RepoRoot)!, "PRIVACY.md")).Replace("\r\n", "\n");

	[Fact]
	public void EverySourcesCopy_IsDescribedAsTheCodeKeepsIt_TheSameInThePolicyAndInSettings()
	{
		// the owner, 2026-11-22: the column reads as Nixie's own copy of public lists, not the user's data, and the "What is
		// sent" cards say the same words (OutsideKeep, made from the sources' rules)
		var policy = Policy;
		Assert.Contains("| Nixie's own copy (public lists, not your data) |", policy, StringComparison.Ordinal);
		var hub = new OutsideHub(new HttpClient(new FuncHandler(_ => throw new InvalidOperationException())), OutsideRouting.Real, "1.7.0", new OutsideCache(OutsideKit.TempFolder()), new MemoryStore());
		var keyless = new OutsideSourcesSettingsViewModel(hub);
		var trending = new TrendingSourcesSettingsViewModel(new TrendingSources(hub, null, "client-id-for-the-test", tmdbAppToken: TrendingFake.AppToken), new TmdbToken(new MemoryStore()));
		var cards = keyless.Switches.Select(s => (s.Id, s.WhatIsSent)).Concat(trending.Switches.Select(s => (s.Id, s.WhatIsSent))).ToList();
		Assert.Equal(OutsideSources.All.Count, cards.Count);
		foreach (var source in OutsideSources.All)
		{
			var words = OutsideKeep.Describe(source.Id);
			Assert.Contains($"| {words} |", policy, StringComparison.Ordinal);
			Assert.EndsWith(words, cards.Single(c => c.Id == source.Id).WhatIsSent, StringComparison.Ordinal);
		}

		Assert.Equal("Nixie keeps its own copy of these public lists. Refreshed weekly; the last copy is used for up to 6 months if TMDb can't be reached.", OutsideKeep.Describe(OutsideSourceId.TmdbExports));
		Assert.Equal("Nixie keeps its own copy of these public lists. Refreshed daily; the last copy is used for up to 7 days if TMDb can't be reached.", OutsideKeep.Describe(OutsideSourceId.TmdbTrending));
		Assert.Equal("Nixie keeps its own copy of these public lists. Refreshed weekly; the last copy is used for up to 60 days if Wikidata can't be reached.", OutsideKeep.Describe(OutsideSourceId.Wikidata));
		Assert.StartsWith("Nixie keeps its own copy of these public lists. Refreshed every 6 hours", OutsideKeep.Describe(OutsideSourceId.Trakt), StringComparison.Ordinal);
		Assert.EndsWith("the last copy is used for up to 24 hours if Trakt can't be reached.", OutsideKeep.Describe(OutsideSourceId.Trakt), StringComparison.Ordinal);
		Assert.Contains("| Nixie's own TMDb key (or yours, if you enter one) |", policy, StringComparison.Ordinal);
		Assert.Contains("at most 24 hours for Trakt,\n  7 days for TMDb trending, 60 days for Wikidata and 6 months for TMDb's export files", policy, StringComparison.Ordinal);
		Assert.Equal(TimeSpan.FromHours(24), OutsideSources.Trakt.MaxAge);
		Assert.Equal(TimeSpan.FromDays(7), OutsideSources.TmdbTrending.MaxAge);
		Assert.Equal(TimeSpan.FromDays(60), OutsideSources.Wikidata.MaxAge);
		Assert.Equal(TimeSpan.FromDays(182), OutsideSources.TmdbExports.MaxAge);
		Assert.DoesNotContain("About a week", policy, StringComparison.Ordinal);
		Assert.DoesNotContain("kept at most", policy, StringComparison.Ordinal);
	}

	[Fact]
	public void TheUpdateSwitch_IsWhereSettingsHasIt_AndTheDownloadIsNamed()
	{
		var policy = Policy;
		Assert.Contains("**Settings → Updates → Check for updates**", policy, StringComparison.Ordinal);
		Assert.DoesNotContain("Settings → About → Check for updates", policy, StringComparison.Ordinal);
		Assert.Contains("downloads its installer and checksum from GitHub", policy, StringComparison.Ordinal);
		Assert.DoesNotContain("Only that request is sent", policy, StringComparison.Ordinal);
		var updates = File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin", "Controls", "UpdateSettingsPanel.xaml"));
		Assert.Contains("Text=\"Updates\"", updates, StringComparison.Ordinal);
		Assert.Contains("Header=\"Check for updates\"", updates, StringComparison.Ordinal);
	}

	/// <summary>
	/// 1.23: the policy was three releases behind ("Last updated for Nixie 1.20") while friend status and the relay room shipped. Its
	/// version is the app's (major and minor), it names both, and the numbers it gives are the relay's own (tools\friend-inbox) and Nixie's.
	/// </summary>
	[Fact]
	public void ThePolicy_IsOfThisVersion_AndNamesFriendStatusAndTheRelayRoom_WithTheRelaysOwnNumbers()
	{
		var policy = Policy;
		var repo = Path.GetDirectoryName(HomeAndLibraryXamlTests.RepoRoot)!;
		var app = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin", "FluentFin.csproj")), @"<Version Condition="" '\$\(BuildVersion\)' == '' "">(\d+\.\d+)\.\d+</Version>");
		Assert.True(app.Success, "the app's version is not where it was in FluentFin.csproj");
		var said = System.Text.RegularExpressions.Regex.Match(policy, @"^\*Last updated for Nixie (\d+\.\d+) \(", System.Text.RegularExpressions.RegexOptions.Multiline);
		Assert.True(said.Success, "PRIVACY.md has no 'Last updated for Nixie' line");
		Assert.Equal(app.Groups[1].Value, said.Groups[1].Value);

		// friend status: off by default, per friend, what the server sees, the age limit, and that an invite is another matter
		Assert.Contains("### Friend status", policy, StringComparison.Ordinal);
		Assert.Contains("Friend status is off until you turn it on", policy, StringComparison.Ordinal);
		Assert.Contains("**A friend sees your status only if you choose it** on their card: **Nothing**, **Online status**, or **What I'm watching**.", policy, StringComparison.Ordinal);
		Assert.Contains("until you answer that friend sees nothing", policy, StringComparison.Ordinal);
		Assert.Contains("An update never turns\nit on", policy, StringComparison.Ordinal);
		Assert.Contains("A profile with an age limit never sends a title", policy, StringComparison.Ordinal);
		Assert.Contains("it sends no title until it can", policy, StringComparison.Ordinal);
		Assert.Contains("a Watch together invite is something you send yourself, and it does carry the title's public ids", policy, StringComparison.Ordinal);

		// the relay room: what it sees, what it can't read, and how
		Assert.Contains("### The relay room", policy, StringComparison.Ordinal);
		Assert.Contains("the room's id", policy, StringComparison.Ordinal);
		Assert.Contains("both IP addresses", policy, StringComparison.Ordinal);
		Assert.Contains("AES-256-GCM", policy, StringComparison.Ordinal);
		Assert.Contains("**A typed-address invite never uses the room.**", policy, StringComparison.Ordinal);
		Assert.Contains("that your friend will see your IP address, before you press Join", policy, StringComparison.Ordinal);

		// what was wrong in 1.22's text, gone
		Assert.DoesNotContain("your account or what you watch", policy, StringComparison.Ordinal);
		Assert.DoesNotContain("the counts under scrambled marks, not the key or address", policy, StringComparison.Ordinal);
		Assert.Contains("there the server stores key ids as they are", policy, StringComparison.Ordinal);

		// the numbers, from the relay's source and Nixie's
		var slots = File.ReadAllText(Path.Combine(repo, "tools", "friend-inbox", "src", "friends", "slots.js"));
		var room = File.ReadAllText(Path.Combine(repo, "tools", "friend-inbox", "src", "friends", "room.js"));
		var box = File.ReadAllText(Path.Combine(repo, "tools", "friend-inbox", "src", "box.js"));
		Assert.Contains("export const MAX_GRANTS = 16;", slots, StringComparison.Ordinal);
		Assert.Contains("lets each friend's key (16 at most)", policy, StringComparison.Ordinal);
		Assert.Contains("export const ROOM_LIFE_MS = 12 * 3600 * 1000;", room, StringComparison.Ordinal);
		Assert.Contains("is deleted 12 hours after it was opened", policy, StringComparison.Ordinal);
		Assert.Contains("export const MAX_AGE_MS = 30 * 24 * 3600 * 1000;", box, StringComparison.Ordinal);
		Assert.Contains("or after 30 days", policy, StringComparison.Ordinal);
		Assert.Contains("await this.box.wakeBy(now + 24 * HOUR);", slots, StringComparison.Ordinal); // the sweep that deletes a status that ran out
		Assert.Contains("handed out for 15 minutes at most (an \"offline\" for 1 minute), and the server deletes it within\n    about a day after that", policy, StringComparison.Ordinal);
		Assert.Equal(TimeSpan.FromMinutes(1), FluentFin.Core.Social.Sync.FriendSync.GoodbyeKeep);
		var sync = File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin.Core", "Social", "Sync", "FriendSync.cs"));
		Assert.Contains("? GoodbyeKeep : InFront ? TimeSpan.FromMinutes(4) : TimeSpan.FromMinutes(15);", sync, StringComparison.Ordinal);
	}

	[Fact]
	public void Jellyseerr_IsNamed_OnlyWhenTheUserSetsItUp()
	{
		var policy = Policy;
		Assert.Contains("**Jellyseerr**, only if you set up your own Jellyseerr server in **Settings → Integrations**", policy, StringComparison.Ordinal);
		Assert.Contains("image proxy", policy, StringComparison.Ordinal);
	}
}
