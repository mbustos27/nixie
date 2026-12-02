using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.10 (silo, B2's review of B0): which household profile, on which account, a Jellyfin-layer user is (Silo's jellycompat-api.md:
/// "A Jellyfin user is one household profile on one account"; its name "username#profile", or the bare account name for the profile
/// named like the account). Checked live on the local QA server: the layer names the user as typed, case kept.
/// </summary>
public sealed class SiloLayerUserTests
{
	private static readonly SiloProfile Main = new("p1", "Main", HasPin: false, IsPrimary: true);
	private static readonly SiloProfile Kid = new("p2", "Kid", HasPin: true, IsPrimary: false);
	private static readonly SiloProfile Alice = new("p3", "alice", HasPin: false, IsPrimary: false);

	[Theory]
	[InlineData("alice#Kid", "alice", "Kid")]
	[InlineData(" alice # Kid ", "alice", "Kid")]
	[InlineData("alice", "alice", null)]
	[InlineData("alice#", "alice", null)]
	[InlineData("", "", null)]
	public void Parse_SplitsTheAccountAndTheProfile(string name, string account, string? profile) =>
		Assert.Equal((account, profile), SiloLayerUser.Parse(name));

	[Theory]
	[InlineData("alice#Kid", "p2")] // the profile after the #, a PIN one too
	[InlineData("ALICE#KID", "p2")] // the layer keeps the case typed
	[InlineData("alice#Main", "p1")]
	[InlineData("alice", "p3")] // a bare name: the profile named like the account first
	[InlineData("alice#Teen", null)]
	[InlineData("", null)]
	public void ProfileOf_IsTheJellyfinUsersOwn(string jellyfinUser, string? id) =>
		Assert.Equal(id, SiloLayerUser.ProfileOf([Main, Kid, Alice], jellyfinUser)?.Id);

	[Fact]
	public void ABareName_WithNoProfileSoNamed_IsThePrimaryProfile_OnlyWithoutAPin()
	{
		Assert.Equal("p1", SiloLayerUser.ProfileOf([Main, Kid], "bob")?.Id);
		Assert.Null(SiloLayerUser.ProfileOf([Main with { HasPin = true }, Kid], "bob")); // Silo signs no bare name in there
	}

	[Theory]
	[InlineData("alice#Kid", "alice", null, true)]
	[InlineData("Alice#Kid", "ALICE", null, true)]
	[InlineData("alice#Kid", "bob", null, false)]
	[InlineData("adir#Kid", "alice", "adir", true)] // the account's name at the server's directory (LDAP)
	[InlineData("alice", "", null, false)]
	[InlineData("", "alice", null, false)]
	public void IsAccountOf_ComparesTheAccountPart(string jellyfinUser, string account, string? directory, bool same) =>
		Assert.Equal(same, SiloLayerUser.IsAccountOf(jellyfinUser, account, directory));
}
