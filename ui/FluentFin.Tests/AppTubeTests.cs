using System.Text.RegularExpressions;
using FluentFin.Services;

namespace FluentFin.Tests;

/// <summary>
/// The review of wip/113-brand (2026-12-09): the window's icon in the accent (AppTube) is made off the UI thread and saved in
/// Nixie's data folder. Picking Teal, Blue, Teal within a moment ran two jobs for one color: they shared one ".part" file (a
/// sharing violation), only the newest job could set the icon (so it stayed Blue), the queued set wasn't guarded against the
/// window closing, and a part file left by an exit mid-write stayed for good.
/// </summary>
public sealed class AppTubeTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "FluentFinTests", "apptube-" + Guid.NewGuid().ToString("N"));

	public AppTubeTests() => Directory.CreateDirectory(_folder);

	public void Dispose()
	{
		try
		{
			Directory.Delete(_folder, recursive: true);
		}
		catch (IOException)
		{
		}
	}

	private static string AppFile(params string[] parts) => AppVersionTests.FindUp(Path.Combine(["ui", "FluentFin", .. parts]));

	[Fact]
	public void Jobs_for_one_color_at_once_each_save_through_their_own_part_file()
	{
		var path = Path.Combine(_folder, "Nixie-12A594-4c9489cee12c-t1.ico");
		var bytes = new byte[96 * 1024];
		new Random(7).NextBytes(bytes);
		for (var round = 0; round < 20; round++)
		{
			// eight jobs for the same color at the same moment, as Teal, Blue, Teal and more would start them
			var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();
			using var go = new ManualResetEventSlim();
			var jobs = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
			{
				go.Wait();
				try
				{
					AppTube.Save(path, bytes);
				}
				catch (Exception ex)
				{
					errors.Add(ex);
				}
			})).ToArray();
			go.Set();
			Task.WaitAll(jobs);
			Assert.True(errors.IsEmpty, $"round {round}: {string.Join("; ", errors.Select(e => e.GetType().Name + ": " + e.Message))}");
			Assert.Equal(bytes, File.ReadAllBytes(path));
			Assert.Empty(Directory.GetFiles(_folder, "*.part"));
		}
	}

	[Fact]
	public void A_made_icon_is_set_whenever_its_color_is_still_wanted_and_the_set_is_guarded()
	{
		var code = File.ReadAllText(AppFile("Services", "AppTube.cs"));
		var enqueued = Regex.Match(code, @"queue\.TryEnqueue\(\(\) =>\s*\{(?<body>.*?)\n\t\t\t\t\}\);", RegexOptions.Singleline);
		Assert.True(enqueued.Success, "the made icon is set from a callback queued on the UI thread");
		var body = enqueued.Groups["body"].Value;
		// whenever the color is still the one wanted: no "newest job only" ticket
		Assert.Contains("AccentTheme.TubeGlow == glow", body);
		Assert.DoesNotContain("_wanted", code);
		// guarded: SetIcon inside a try whose catch takes any exception (the window closing as Nixie exits)
		var guarded = Regex.Match(body, @"try\s*\{(?<inner>.*?)\}\s*catch \(Exception", RegexOptions.Singleline);
		Assert.True(guarded.Success && guarded.Groups["inner"].Value.Contains("SetIcon(window, path", StringComparison.Ordinal),
			"the queued SetIcon is inside a try/catch");
	}

	[Fact]
	public void Prune_clears_a_part_file_left_behind_but_not_one_still_being_written()
	{
		var keep = Path.Combine(_folder, "Nixie-12A594-4c9489cee12c-t1.ico");
		File.WriteAllBytes(keep, [1, 2, 3]);
		var now = DateTime.UtcNow;
		var left = Path.Combine(_folder, "Nixie-3E63DD-4c9489cee12c-t1.ico.0123456789abcdef0123456789abcdef.part");
		File.WriteAllBytes(left, [4]);
		File.SetLastWriteTimeUtc(left, now - TimeSpan.FromMinutes(10));
		var writing = Path.Combine(_folder, "Nixie-E5484D-4c9489cee12c-t1.ico.fedcba9876543210fedcba9876543210.part");
		File.WriteAllBytes(writing, [5]);
		File.SetLastWriteTimeUtc(writing, now - TimeSpan.FromSeconds(2));

		AppTube.Prune(_folder, keep, now);

		Assert.True(File.Exists(keep), "the icon shown stays");
		Assert.False(File.Exists(left), "a part file left by an exit mid-write goes");
		Assert.True(File.Exists(writing), "a young part file may be another job's, still being written");
	}

	[Fact]
	public void Prune_still_keeps_the_newest_current_icons_and_drops_an_older_logos()
	{
		var keep = Path.Combine(_folder, "Nixie-12A594-4c9489cee12c-t1.ico");
		File.WriteAllBytes(keep, [1]);
		var other = Path.Combine(_folder, "Nixie-3E63DD-4c9489cee12c-t1.ico");
		File.WriteAllBytes(other, [2]);
		var olderLogo = Path.Combine(_folder, "Nixie-3E63DD-000000000000-t1.ico");
		File.WriteAllBytes(olderLogo, [3]);

		AppTube.Prune(_folder, keep, DateTime.UtcNow);

		Assert.True(File.Exists(keep));
		Assert.True(File.Exists(other), "another color of the same logo stays (up to KeepAtMost)");
		Assert.False(File.Exists(olderLogo), "an icon of an older logo goes");
	}
}
