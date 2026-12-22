namespace FluentFin.Core.Tests;

/// <summary>
/// 1.21.1 (S3, S4): which of a saved server's addresses is used, with the network's facts passed in. The address that just
/// answered wasn't the one used to sign in when Windows reported no internet, and an empty address was answered while the
/// other one was filled.
/// </summary>
public sealed class ServerAddressChoice1211Tests : IDisposable
{
	private const string Lan = "http://192.168.1.20:8096";
	private const string Open = "https://media.example.org";
	private static readonly string[] Home = ["HomeWifi"];
	private static readonly string[] Cafe = ["CafeWifi"];

	public void Dispose() => ServerAddressChoice.Forget();

	public static TheoryData<bool, bool, string, string> Rows()
	{
		var rows = new TheoryData<bool, bool, string, string>();
		foreach (var internet in (bool[])[true, false])
		{
			foreach (var atHome in (bool[])[true, false])
			{
				foreach (var local in (string[])["", Lan])
				{
					foreach (var open in (string[])["", Open])
					{
						rows.Add(internet, atHome, local, open);
					}
				}
			}
		}

		return rows;
	}

	[Theory]
	[MemberData(nameof(Rows))]
	public void TheAddress_IsNeverEmpty_WhileEitherIsFilled(bool internet, bool atHome, string local, string open)
	{
		var picked = ServerAddressChoice.Pick(local, open, internet, atHome ? Home : Cafe, Home);

		Assert.Equal(local.Length == 0 && open.Length == 0, picked.Length == 0);
		if (local.Length > 0 && open.Length > 0)
		{
			// both known: the old preference (local with no internet or on the server's own network, else public)
			Assert.Equal(!internet || atHome ? local : open, picked);
		}
	}

	[Fact]
	public void TheAddressThatAnswered_IsUsed_OnThatNetwork_UntilItChanges()
	{
		// S3: Windows reports no internet (a blocked probe, a VPN); the public name answered; the server's own LAN address is saved
		ServerAddressChoice.NoteAnswered("server-1", Open, internetAvailable: false, Cafe);

		var answered = ServerAddressChoice.AnsweredFor("server-1", internetAvailable: false, Cafe);
		Assert.Equal(Open, ServerAddressChoice.Pick(Lan, Open, internetAvailable: false, Cafe, Home, answered));
		Assert.Equal(Lan, ServerAddressChoice.Pick(Lan, Open, internetAvailable: false, Cafe, Home)); // (what it answered before: the sign-in failed)

		// another network, or the internet back: the rule again (what answered there is not known here)
		Assert.Null(ServerAddressChoice.AnsweredFor("server-1", internetAvailable: false, Home));
		Assert.Null(ServerAddressChoice.AnsweredFor("server-1", internetAvailable: true, Cafe));
		Assert.Null(ServerAddressChoice.AnsweredFor("server-2", internetAvailable: false, Cafe));
		Assert.Null(ServerAddressChoice.AnsweredFor(null, internetAvailable: false, Cafe));

		ServerAddressChoice.NoteAnswered("server-1", "", internetAvailable: false, Cafe); // nothing answered: what did is kept
		Assert.Equal(Open, ServerAddressChoice.AnsweredFor("server-1", internetAvailable: false, Cafe));
		ServerAddressChoice.Forget("server-1");
		Assert.Null(ServerAddressChoice.AnsweredFor("server-1", internetAvailable: false, Cafe));
	}

	[Fact]
	public void TheApp_AsksTheRule_AndNotesTheAddressThatAnswered()
	{
		var helper = ClearPaths.Text("FluentFin", "Helpers", "Extensions.cs");
		var url = helper[helper.IndexOf("public static string GetServerUrl(", StringComparison.Ordinal)..helper.IndexOf("public static void NoteAnswered(", StringComparison.Ordinal)];
		Assert.Contains("ServerAddressChoice.Pick(server.LocalUrl, server.PublicUrl,", url, StringComparison.Ordinal);
		Assert.Contains("ServerAddressChoice.AnsweredFor(server.Id,", url, StringComparison.Ordinal);
		Assert.DoesNotContain("return server.LocalUrl;", url, StringComparison.Ordinal);

		var select = ClearPaths.Text("FluentFin", "ViewModels", "SelectServerViewModel.cs");
		var build = select[select.IndexOf("private SavedServer BuildServer(string url, PublicSystemInfo info)", StringComparison.Ordinal)..];
		build = build[..build.IndexOf("return server;", StringComparison.Ordinal)];
		Assert.Contains("server.NoteAnswered(url);", build, StringComparison.Ordinal);
		Assert.Contains("ServerAddressChoice.NoteAnswered(server?.Id, url, connection.IsInternetAvailable, [.. connection.NetworkNames]);", helper, StringComparison.Ordinal);
		// S4: a public address added on the server's own network is kept as the public one too
		Assert.Contains("server.PublicUrl = url;", build[build.IndexOf("if (isLocalAddress)", StringComparison.Ordinal)..build.IndexOf("else", StringComparison.Ordinal)], StringComparison.Ordinal);
	}
}
