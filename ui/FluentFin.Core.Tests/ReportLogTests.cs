using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.15 (report, R2): the saved log is anonymised, and a log holding every kind of secret comes out clean.</summary>
public class ReportLogTests
{
	private static ReportLogScrub Scrub() => new(
		[(["https://media.fancyhome.net:8920", "http://192.168.1.20:8096", null], "Fancy Home Media"), (["silo.example.org"], "Bob's Silo")],
		["Alexandria", "Bo", "Dev"]);

	[Theory]
	[InlineData("GET https://media.fancyhome.net:8920/Items?api_key=abcd1234abcd1234 failed", "server-1")]
	[InlineData("connect to 192.168.1.20:8096 timed out", "server-1")]
	[InlineData("http://192.168.1.20:8096/Users/Me", "server-1")]
	[InlineData("Auth: MediaBrowser Client=\"Nixie\", DeviceId=\"d\", Token=\"abcd1234abcd1234\"", "***")]
	[InlineData("X-Emby-Token: abcd1234abcd1234", "***")]
	[InlineData("signed in as Alexandria on Fancy Home Media", "user-1")]
	[InlineData("user=Bo", "user-2")]
	[InlineData("file C:\\Users\\Alexandria\\AppData\\Local\\Nixie\\Logs\\log.txt", "C:\\Users\\user\\")]
	[InlineData("contact alexandria.smith@gmail.com", "email-address")]
	[InlineData("GET https://other.example.com/Videos/1/stream?st=SIGNEDREF", "server-address")]
	[InlineData("retry 10.20.30.40", "ip-address")]
	[InlineData("https://user:hunter2@host.example.net/x", "server-address")]
	public void Scrub_RemovesWhatNamesAPlaceOrAPerson(string line, string expectedSomewhere)
	{
		var clean = Scrub().Scrub(line);

		Assert.Contains(expectedSomewhere, clean);
		foreach (var secret in new[] { "fancyhome", "192.168.1.20", "abcd1234", "Alexandria", "alexandria.smith", "hunter2", "SIGNEDREF", "10.20.30.40", "other.example.com", "host.example.net", "Fancy Home" })
		{
			Assert.DoesNotContain(secret, clean, StringComparison.OrdinalIgnoreCase);
		}
	}

	[Theory]
	[InlineData("Connection to nas.tail1234.ts.net failed", "nas.tail1234")]
	[InlineData("retry old-server.example.org after 3 s", "old-server")]
	[InlineData("connect to fe80::1c2:3ff:fe4a:5b6c refused", "fe80")]
	[InlineData("listening on [2001:db8::7]:8096", "2001:db8")]
	[InlineData("bind ::1 done", "::1")]
	[InlineData("open \\\\NAS\\media\\film.mkv", "NAS")]
	[InlineData("ping homeserver.local ok", "homeserver")]
	public void Scrub_RemovesAddressesNoSavedServerOwns(string line, string leaked)
	{
		var clean = Scrub().Scrub(line);

		Assert.DoesNotContain(leaked, clean, StringComparison.OrdinalIgnoreCase);
	}

	[Theory]
	[InlineData("2026-12-15 10:04:05.123 -08:00 [INF] Nixie 1.15.0 started")]
	[InlineData("took 12:30:45 and mpv.exe v0.41.0 System.Net.Http")]
	[InlineData("GET https://api.github.com/repos/x/y 200")]
	public void Scrub_LeavesTimesVersionsAndPublicHosts(string line) => Assert.Equal(line, Scrub().Scrub(line));

	[Fact]
	public void Scrub_KeepsWhatItShould()
	{
		var scrub = Scrub();

		// a timestamp, a version, the app's own public services, and words that merely contain a short name
		Assert.Equal("2026-12-15 10:04:05.123 -08:00 [INF] Nixie 1.15.0 started", scrub.Scrub("2026-12-15 10:04:05.123 -08:00 [INF] Nixie 1.15.0 started"));
		Assert.Contains("https://api.github.com/repos/mbustos27/nixie/releases/latest", scrub.Scrub("GET https://api.github.com/repos/mbustos27/nixie/releases/latest 200"));
		Assert.Equal("The Boston Bonus Device", scrub.Scrub("The Boston Bonus Device")); // "Bo" only in a name field, "Dev" too
		Assert.Equal("Home loaded 12 rows in 340 ms", scrub.Scrub("Home loaded 12 rows in 340 ms"));
		Assert.Equal("", scrub.Scrub(""));
		Assert.Equal("", scrub.Scrub(null));
	}

	[Fact]
	public void Scrub_NamesAreNumberedPerServerAndUser()
	{
		var clean = Scrub().Scrub("media.fancyhome.net and silo.example.org; Fancy Home Media vs Bob's Silo; Alexandria");

		Assert.Equal("server-1 and server-2; server-1-name vs server-2-name; user-1", clean);
	}

	[Fact]
	public void Scrub_WithNoNames_StillMasksTokensAddressesAndTheAccountFolder()
	{
		var clean = ReportLogScrub.Empty.Scrub("http://10.0.0.5:8096/Items?api_key=zzzzzzzz C:\\Users\\Someone\\x token=\"abc\"");

		Assert.DoesNotContain("10.0.0.5", clean);
		Assert.DoesNotContain("zzzzzzzz", clean);
		Assert.DoesNotContain("Someone", clean);
	}

	[Fact]
	public void Save_WritesTheNewestLines_Scrubbed_AndKeepsFiveFiles()
	{
		var root = Path.Combine(Path.GetTempPath(), "nixie-reportlog-" + Guid.NewGuid().ToString("N"));
		var logs = Path.Combine(root, "Logs");
		var reports = Path.Combine(root, "Reports");
		Directory.CreateDirectory(logs);
		try
		{
			var lines = Enumerable.Range(0, ReportLog.AppLines + 200).Select(i => $"2026-12-15 10:00:00.000 -08:00 [INF] line {i} https://media.fancyhome.net:8920/x?api_key=abcd1234 by Alexandria").ToList();
			File.WriteAllLines(Path.Combine(logs, "log20261214.txt"), ["OLD DAY"]);
			File.SetLastWriteTimeUtc(Path.Combine(logs, "log20261214.txt"), DateTime.UtcNow.AddDays(-1));
			// the live log is still held open for writing by Serilog
			using var live = new FileStream(Path.Combine(logs, "log20261215.txt"), FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
			using (var w = new StreamWriter(live, leaveOpen: true))
			{
				foreach (var l in lines)
				{
					w.WriteLine(l);
				}

				w.Flush();
			}

			File.WriteAllText(Path.Combine(logs, "mpv-backend.log"), "backend 192.168.1.20 ok\n");
			string path = "";
			for (var i = 0; i < 7; i++)
			{
				path = ReportLog.Save("1.15.0", logs, reports, Scrub(), new DateTimeOffset(2026, 12, 15, 10, 0, i, TimeSpan.FromHours(-8)));
				File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-7 + i));
			}

			var text = File.ReadAllText(path);
			Assert.Contains("line 1699", text);
			Assert.DoesNotContain("line 199 ", text); // before the newest 1500
			Assert.DoesNotContain("OLD DAY", text);
			Assert.Contains("backend ip-address", text.Replace("server-1", "ip-address"));
			Assert.Contains("server-1", text);
			Assert.DoesNotContain("fancyhome", text);
			Assert.DoesNotContain("abcd1234", text);
			Assert.DoesNotContain("Alexandria", text);
			Assert.DoesNotContain("192.168.1.20", text);
			Assert.Contains("Nothing was sent anywhere", text);
			Assert.Equal(ReportLog.FilesKept, Directory.GetFiles(reports).Length);
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[Fact]
	public void Save_WithNoLogs_SaysSo_AndLongLinesAreCut()
	{
		var root = Path.Combine(Path.GetTempPath(), "nixie-reportlog-" + Guid.NewGuid().ToString("N"));
		try
		{
			var path = ReportLog.Save("1.15.0", Path.Combine(root, "none"), Path.Combine(root, "r"), ReportLogScrub.Empty, DateTimeOffset.Now);
			Assert.Contains("(no lines)", File.ReadAllText(path));

			var text = ReportLog.Compose("1.15.0", DateTimeOffset.Now, [new string('x', 5000)], [], ReportLogScrub.Empty);
			Assert.Contains("[cut]", text);
			Assert.True(text.Length < 2000);
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}
}
