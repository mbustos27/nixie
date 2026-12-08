using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Tests;

/// <summary>
/// fluentfin-mpv (release 1.0): the release has no VLC or Flyleaf libraries, so it offers only MPV and Windows Media Player,
/// and a saved VLC or Flyleaf choice plays with MPV instead of failing. A dev build, with both folders, offers all four.
/// </summary>
public sealed class MediaPlayerAvailabilityTests : IDisposable
{
	private const string App = @"C:\FluentFinMPV";
	private readonly string _root = Path.Combine(Path.GetTempPath(), "FluentFinTests", Guid.NewGuid().ToString("N"));

	private static MediaPlayerAvailability Folder(bool vlc, bool ffmpeg) => MediaPlayerAvailability.InFolder(App,
		path => vlc && path == Path.Combine(App, "libvlc", "win-x64", "libvlc.dll"),
		(folder, pattern) => ffmpeg && folder == Path.Combine(App, "FFMpeg") && pattern == "avcodec-*.dll"
			? [Path.Combine(folder, "avcodec-63.dll")]
			: throw new DirectoryNotFoundException(folder));

	[Fact]
	public void ARelease_OffersMpvAndWindowsMediaPlayerOnly()
	{
		var release = Folder(vlc: false, ffmpeg: false);

		Assert.Equal([MediaPlayerType.Mpv, MediaPlayerType.WindowsMediaPlayer], SettingsViewModel.OfferedPlayers(release).Select(x => x.Type));
		Assert.Equal("mpv", SettingsViewModel.OfferedPlayers(release)[0].Name);
	}

	[Fact]
	public void ADevBuild_WithBothFolders_OffersAllFour()
	{
		var dev = Folder(vlc: true, ffmpeg: true);

		Assert.Equal(SettingsViewModel.AllMediaPlayers.Select(x => x.Type), SettingsViewModel.OfferedPlayers(dev).Select(x => x.Type));
	}

	[Fact]
	public void EachPlayer_NeedsOnlyItsOwnLibraries()
	{
		var vlcOnly = Folder(vlc: true, ffmpeg: false);
		Assert.True(vlcOnly.IsAvailable(MediaPlayerType.Vlc));
		Assert.False(vlcOnly.IsAvailable(MediaPlayerType.Flyleaf));

		var ffmpegOnly = Folder(vlc: false, ffmpeg: true);
		Assert.False(ffmpegOnly.IsAvailable(MediaPlayerType.Vlc));
		Assert.True(ffmpegOnly.IsAvailable(MediaPlayerType.Flyleaf));
	}

	[Theory]
	[InlineData(MediaPlayerType.Vlc, MediaPlayerType.Mpv)]
	[InlineData(MediaPlayerType.Flyleaf, MediaPlayerType.Mpv)]
	[InlineData(MediaPlayerType.WindowsMediaPlayer, MediaPlayerType.WindowsMediaPlayer)]
	[InlineData(MediaPlayerType.Mpv, MediaPlayerType.Mpv)]
	public void ASavedChoice_TheReleaseCannotRun_PlaysWithMpv(MediaPlayerType saved, MediaPlayerType used)
	{
		var service = new LocalSettingsService(new KnownFolders(_root));
		service.SaveSetting(SettingKeys.MediaPlayerType, saved);

		var settings = new Settings.Settings(service, Folder(vlc: false, ffmpeg: false));

		Assert.Equal(used, settings.MediaPlayer);
		// the saved value stays: the same data folder with a dev build still has its choice
		Assert.Equal(saved, service.ReadSetting(SettingKeys.MediaPlayerType));
	}

	[Fact]
	public void ADevBuild_KeepsASavedVlcChoice()
	{
		var service = new LocalSettingsService(new KnownFolders(_root));
		service.SaveSetting(SettingKeys.MediaPlayerType, MediaPlayerType.Vlc);

		Assert.Equal(MediaPlayerType.Vlc, new Settings.Settings(service, Folder(vlc: true, ffmpeg: true)).MediaPlayer);
	}

	[Fact]
	public void AFolderThatCannotBeRead_HasNoFlyleaf()
	{
		var players = MediaPlayerAvailability.InFolder(App, _ => false, (_, _) => throw new UnauthorizedAccessException());

		Assert.False(players.IsAvailable(MediaPlayerType.Flyleaf));
		Assert.Equal(MediaPlayerType.Mpv, players.OrFallback(MediaPlayerType.Flyleaf));
	}

	/// <summary>
	/// 1.12.3 logs: the release ships no FFMpeg folder, and each start logged a first-chance DirectoryNotFoundException for
	/// it. The running app's look finds no Flyleaf there without anything thrown, and still finds it where the folder is.
	/// </summary>
	[Fact]
	public void TheRunningAppsLook_ThrowsNothing_ForAMissingFFMpegFolder()
	{
		var app = Path.Combine(_root, "app");
		Directory.CreateDirectory(app);
		var thread = Environment.CurrentManagedThreadId;
		var thrown = new List<Exception>();
		void OnThrown(object? _, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e)
		{
			if (Environment.CurrentManagedThreadId == thread && e.Exception.Message.Contains(_root, StringComparison.OrdinalIgnoreCase))
			{
				lock (thrown)
				{
					thrown.Add(e.Exception);
				}
			}
		}

		AppDomain.CurrentDomain.FirstChanceException += OnThrown;
		MediaPlayerAvailability release;
		try
		{
			release = MediaPlayerAvailability.InFolder(app, File.Exists, MediaPlayerAvailability.FilesIn);
		}
		finally
		{
			AppDomain.CurrentDomain.FirstChanceException -= OnThrown;
		}

		Assert.Empty(thrown);
		Assert.False(release.IsAvailable(MediaPlayerType.Flyleaf));
		Assert.Equal(MediaPlayerType.Mpv, release.OrFallback(MediaPlayerType.Flyleaf));

		Directory.CreateDirectory(Path.Combine(app, "FFMpeg"));
		File.WriteAllBytes(Path.Combine(app, "FFMpeg", "avcodec-63.dll"), []);
		Assert.True(MediaPlayerAvailability.InFolder(app, File.Exists, MediaPlayerAvailability.FilesIn).IsAvailable(MediaPlayerType.Flyleaf));
		Assert.Empty(MediaPlayerAvailability.FilesIn(Path.Combine(app, "missing"), "*.dll"));
	}

	/// <summary>1.12.3 logs: the running app looks with <see cref="MediaPlayerAvailability.FilesIn"/>.</summary>
	[Fact]
	public void TheRunningApp_LooksWithTheCheckedFolderLook()
	{
		var code = File.ReadAllText(Path.Combine(RepoUi(), "FluentFin.Core", "Settings", "MediaPlayerAvailability.cs"));

		Assert.Contains("InFolder(AppContext.BaseDirectory, File.Exists, FilesIn)", code);
	}

	private static string RepoUi()
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			if (File.Exists(Path.Combine(dir.FullName, "FluentFin.Core", "FluentFin.Core.csproj")))
			{
				return dir.FullName;
			}
		}

		throw new InvalidOperationException("ui folder not found");
	}

	public void Dispose()
	{
		try
		{
			Directory.Delete(_root, recursive: true);
		}
		catch (DirectoryNotFoundException)
		{
		}
	}
}
