using FluentFin.Core;
using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

public sealed class LocalSettingsServiceTests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "FluentFinTests", Guid.NewGuid().ToString("N"));
	private string SettingsFile => Path.Combine(_root, "LocalSettings.json");

	public void Dispose() => Directory.Delete(_root, true);

	[Fact]
	public void SavedValue_SurvivesRestart_AndLeavesNoTempFile()
	{
		new LocalSettingsService(new KnownFolders(_root)).SaveSetting("Volume", 42);

		var reloaded = new LocalSettingsService(new KnownFolders(_root));

		Assert.Equal(42, reloaded.ReadSetting("Volume", 0));
		Assert.False(File.Exists(SettingsFile + ".tmp"));
		Assert.Empty(Directory.GetFiles(_root, "*.tmp")); // 1.8.1 (BH-181-M1): each write's own temp file is gone too
	}

	// Nixie 1.14.5 (BH-1123-m3): two windows of one copy, each its own service on the one file. Window B signed in (its servers saved)
	// after window A read the file; A's window then moved, and A's write of its place wrote its whole older copy: B's sign-in was gone
	[Fact]
	public void TwoWindows_AMoveInOne_KeepsWhatTheOtherJustSaved_AndEachKeepsItsOwn()
	{
		var setup = new LocalSettingsService(new KnownFolders(_root));
		setup.SaveSetting("Servers", new[] { "first" });
		setup.SaveSetting("Theme", "Classic");

		var a = new LocalSettingsService(new KnownFolders(_root));
		var b = new LocalSettingsService(new KnownFolders(_root));
		Assert.Equal(["first"], a.ReadSetting<string[]>("Servers", []));

		b.SaveSetting("Servers", new[] { "first", "signed in in B" });
		a.SaveSetting("WindowPlacement", "A's place");        // A's window moved
		b.SaveSetting("Theme", "Editorial");
		a.SaveSetting("WindowPlacement", "A's place again");  // and again, after B's other change
		b.SaveSetting("Volume", 42);                          // B never saw A's place: it stays

		var next = new LocalSettingsService(new KnownFolders(_root));
		Assert.Equal(["first", "signed in in B"], next.ReadSetting<string[]>("Servers", []));
		Assert.Equal("Editorial", next.ReadSetting("Theme", ""));
		Assert.Equal("A's place again", next.ReadSetting("WindowPlacement", ""));
		Assert.Equal(42, next.ReadSetting("Volume", 0));
		Assert.Equal(["first", "signed in in B"], a.ReadSetting<string[]>("Servers", [])); // A's copy follows the file once it writes
	}

	// Nixie 1.14.5 (the review of wip/1145-minors, Minor 1): a save whose write failed (the file held open elsewhere) stays this
	// window's: the next save of another key wrote the file's older value back over it
	[WindowsFact(NeedsWindows.HeldFile)]
	public void ASaveWhoseWriteFailed_IsWrittenWithTheNextSave_NotTakenBackFromTheFile()
	{
		var service = new LocalSettingsService(new KnownFolders(_root));
		service.SaveSetting("Theme", "Classic");

		using (new FileStream(SettingsFile, FileMode.Open, FileAccess.Read, FileShare.None))
		{
			Assert.ThrowsAny<Exception>(() => service.SaveSetting("Theme", "Editorial"));
		}

		Assert.Equal("Editorial", service.ReadSetting("Theme", ""));
		service.SaveSetting("Volume", 42);
		Assert.Equal("Editorial", service.ReadSetting("Theme", ""));
		var next = new LocalSettingsService(new KnownFolders(_root));
		Assert.Equal("Editorial", next.ReadSetting("Theme", ""));
		Assert.Equal(42, next.ReadSetting("Volume", 0));
		Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
	}

	// Nixie 1.14.5 (the review's Minor 2): a removed setting stays removed: the next save took it back from the file
	[Fact]
	public void ARemovedSetting_StaysRemoved_ThroughTheNextSave_AndAfterARestart()
	{
		var service = new LocalSettingsService(new KnownFolders(_root));
		service.SaveSetting("Theme", "Classic");
		service.SaveSetting("Volume", 10);

		service.RemoveSetting("Theme");
		service.SaveSetting("Volume", 42);

		Assert.Null(service.ReadSettingRaw("Theme"));
		Assert.Null(service.ReadSettingFromDisk("Theme"));
		var next = new LocalSettingsService(new KnownFolders(_root));
		Assert.Null(next.ReadSettingRaw("Theme"));
		Assert.Equal(42, next.ReadSetting("Volume", 0));

		// another window's later save of it is taken as usual
		next.SaveSetting("Theme", "Cinematic");
		service.SaveSetting("Volume", 43);
		Assert.Equal("Cinematic", service.ReadSetting("Theme", ""));
	}

	// Nixie 1.8.1 (BH-181-M1): a first start's two threads read the missing CollectionsKindsOff at once (the index's publish and
	// Home's fill); both wrote the default into the one JsonObject, which left a property with no name, and every later save
	// and missing-key read threw for the rest of the run (no Made by Nixie, an empty Collections page, Movies and Shows dead)
	[Fact]
	public void ManyThreadsReadingMissingKeys_AndSaving_OnAParsedFile_NothingThrows_AndTheFileKeepsEveryKey()
	{
		const int threads = 8;
		const int reads = 200;
		Directory.CreateDirectory(_root);
		File.WriteAllText(SettingsFile, "{ \"Volume\": 42, \"Kept\": { \"a\": \"1\", \"b\": \"2\" }, \"Servers\": [ { \"Name\": \"one\" } ] }");
		var service = new LocalSettingsService(new KnownFolders(_root));
		using var start = new Barrier(threads);
		var failures = new System.Collections.Concurrent.ConcurrentQueue<Exception>();

		var workers = Enumerable.Range(0, threads).Select(t => new Thread(() =>
		{
			try
			{
				start.SignalAndWait();
				for (var i = 0; i < reads; i++)
				{
					Assert.Equal(i, service.ReadSetting($"Missing{t}_{i}", i));
					if (i % 10 == 0)
					{
						service.SaveSetting($"Saved{t}_{i}", $"value {t} {i}");
						Assert.Equal("1", service.ReadSettingRaw("Kept")?["a"]?.GetValue<string>());
					}
				}
			}
			catch (Exception ex)
			{
				failures.Enqueue(ex);
			}
		})).ToList();
		workers.ForEach(x => x.Start());
		workers.ForEach(x => x.Join());

		Assert.Empty(failures);
		var file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(SettingsFile))!.AsObject();
		Assert.Equal(3 + (threads * reads) + (threads * reads / 10), file.Count);
		Assert.All(file, x => Assert.False(string.IsNullOrEmpty(x.Key)));
		var reloaded = new LocalSettingsService(new KnownFolders(_root));
		for (var t = 0; t < threads; t++)
		{
			for (var i = 0; i < reads; i++)
			{
				Assert.Equal(i, file[$"Missing{t}_{i}"]!.GetValue<int>());
				Assert.Equal(i, reloaded.ReadSetting($"Missing{t}_{i}", -1));
				if (i % 10 == 0)
				{
					Assert.Equal($"value {t} {i}", reloaded.ReadSetting($"Saved{t}_{i}", ""));
				}
			}
		}

		Assert.Equal(42, reloaded.ReadSetting("Volume", 0));
		Assert.Equal("2", reloaded.ReadSettingRaw("Kept")?["b"]?.GetValue<string>());
		Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
	}

	// Nixie 1.8.1 (BH-181-M1): a raw read is a copy, so a caller reading it on its own thread never races a save
	[Fact]
	public void RawRead_IsACopy_TheSavedValueIsUnchanged()
	{
		var service = new LocalSettingsService(new KnownFolders(_root));
		service.SaveSetting("Map", new Dictionary<string, string> { ["a"] = "1" });

		var raw = service.ReadSettingRaw("Map")!.AsObject();
		raw["a"] = "changed";

		Assert.Equal("1", service.ReadSettingRaw("Map")?["a"]?.GetValue<string>());
		Assert.Null(service.ReadSettingRaw("Absent"));
	}

	[Theory]
	[InlineData("")]
	[InlineData("{\"Servers\": [ {\"Disp")]
	[InlineData("[1, 2]")]
	public void UnreadableFile_StartsWithDefaults_AndKeepsCopy(string content)
	{
		Directory.CreateDirectory(_root);
		File.WriteAllText(SettingsFile, content);

		var service = new LocalSettingsService(new KnownFolders(_root));

		Assert.Equal(7, service.ReadSetting("Volume", 7));
		Assert.Equal(content, File.ReadAllText(SettingsFile + ".corrupt"));
	}
}
