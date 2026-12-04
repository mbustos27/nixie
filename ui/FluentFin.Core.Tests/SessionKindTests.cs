using System.Collections.ObjectModel;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S0): a saved sign-in keeps its kind (<see cref="SavedUser.Kind"/>): Silo's native sign-ins say so, every sign-in saved
/// before 1.11 reads as Jellyfin, and a kind this version doesn't know (a later Nixie's) reads as Jellyfin without losing the server list.
/// </summary>
public sealed class SessionKindTests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "nixie-kind-" + Guid.NewGuid().ToString("N"));

	public SessionKindTests() => Directory.CreateDirectory(_root);

	public void Dispose() => Directory.Delete(_root, recursive: true);

	private ILocalSettingsService Settings() => new LocalSettingsService(new KnownFolders(_root));

	private void WriteSettings(string json) => File.WriteAllText(Path.Combine(_root, KnownFolders.SettingsFileName), json);

	[Fact]
	public void ASilosSignIn_IsSavedAsSilo_AndReadBack()
	{
		Settings().SaveSetting(SettingKeys.Servers, new ObservableCollection<SavedServer>
		{
			new() { DisplayName = "Silo", LocalUrl = "http://127.0.0.1:8290", Users = [new SavedUser { Username = "alice", Kind = ServerSessionKind.Silo }, new SavedUser { Username = "bob" }] },
		});

		Assert.Contains("\"Kind\": \"Silo\"", File.ReadAllText(Path.Combine(_root, KnownFolders.SettingsFileName)), StringComparison.Ordinal);
		var users = Assert.Single(Settings().ReadSetting(SettingKeys.Servers)).Users;
		Assert.Equal(ServerSessionKind.Silo, users[0].Kind);
		Assert.Equal(ServerSessionKind.Jellyfin, users[1].Kind);
	}

	[Fact]
	public void ASignInSavedBefore111_ReadsAsJellyfin()
	{
		WriteSettings("""{"Servers":[{"DisplayName":"Home","PublicUrl":"http://jf:8096","Users":[{"Username":"alice","Password":"","Token":"","Silo":""}]}]}""");
		var user = Assert.Single(Assert.Single(Settings().ReadSetting(SettingKeys.Servers)).Users);
		Assert.Equal("alice", user.Username);
		Assert.Equal(ServerSessionKind.Jellyfin, user.Kind);
	}

	[Theory]
	[InlineData("\"Plex\"")]
	[InlineData("7")]
	[InlineData("null")]
	[InlineData("\"silo\"")]
	// the review's Minor 5: an object or a list is read past whole
	[InlineData("""{"Name":"Silo","Since":2}""")]
	[InlineData("""["Silo",{"a":[1,2]}]""")]
	[InlineData("{}")]
	public void AKindThisVersionDoesNotKnow_ReadsAsJellyfin_AndTheListStays(string kind)
	{
		WriteSettings($$"""{"Servers":[{"DisplayName":"Home","Users":[{"Username":"alice","Kind":{{kind}}},{"Username":"bob","Kind":"Silo"}]}]}""");
		var users = Assert.Single(Settings().ReadSetting(SettingKeys.Servers)).Users;
		Assert.Equal(2, users.Count);
		Assert.Equal(kind == "\"silo\"" ? ServerSessionKind.Silo : ServerSessionKind.Jellyfin, users[0].Kind); // a name in any case is Silo's
		Assert.Equal(ServerSessionKind.Silo, users[1].Kind);
	}

	[Fact]
	public void TheSessionsKind_IsJellyfin_UntilASignInSaysOtherwise() =>
		Assert.Equal(ServerSessionKind.Jellyfin, SessionInfo.Kind);
}
