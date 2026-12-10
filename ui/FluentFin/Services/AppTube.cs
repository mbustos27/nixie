using System.Diagnostics;
using FluentFin.Core;
using FluentFin.Core.Theming;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.13 brand (the owner's "3 plus 4", part 4): the nixie tube inside the app glows in the accent the user picked, live
/// and after a restart (<see cref="AccentTheme.TubeGlow"/>, recolored by <see cref="TubeTint"/>):
/// <list type="bullet">
/// <item>the window's icon (<c>AppWindow.SetIcon</c>), which is also what Alt+Tab and the taskbar button show while Nixie
/// runs. Nixie's own color is the shipped Assets\Nixie.ico itself; any other is made once, off the UI thread, and kept in
/// Nixie's own data folder (<c>Icons\</c>, never %TEMP%), so the next start sets it at once from the saved copy;</item>
/// <item>the in-app logo pictures (<see cref="Picture"/>: About's), made from Assets\Nixie-&lt;size&gt;.png.</item>
/// </list>
/// What can't follow keeps Nixie's own color: the exe's and the Start menu's icon, a pinned taskbar button while Nixie isn't
/// running, and the installer. UI thread, but the making of a new icon.
/// </summary>
public static class AppTube
{
	/// <summary>The icon shipped beside Nixie.exe (the default, Nixie's own color).</summary>
	public const string DefaultIcon = "Assets/Nixie.ico";

	/// <summary>The folder in Nixie's data folder the recolored icons are kept in.</summary>
	public const string FolderName = "Icons";

	/// <summary>At most this many recolored icons are kept (the nine choices, a theme's own and a few spare).</summary>
	public const int KeepAtMost = 16;

	private static WindowEx? _window;
	private static string? _folder;
	private static ILogger? _log;
	private static int _wanted; // a counter: a late icon for a color no longer wanted is never set

	/// <summary>The icon the window was last given (the default's relative path or a recolored copy's full path), for logs and tests.</summary>
	public static string? CurrentIcon { get; private set; }

	/// <summary>The glow of the icon set last.</summary>
	public static Rgb? CurrentGlow { get; private set; }

	/// <summary>Raised on the UI thread after the tube's color changed (the pictures from <see cref="Picture"/> follow it).</summary>
	public static event EventHandler? Changed;

	/// <summary>Follows the accent from now on (once, after <see cref="AccentTheme.Attach"/>, before the window shows).</summary>
	public static void Attach(WindowEx window, KnownFolders folders, ILogger? log)
	{
		_window = window;
		_folder = Path.Combine(folders.ApplicationData, FolderName);
		_log = log;
		AccentTheme.Changed -= OnAccentChanged;
		AccentTheme.Changed += OnAccentChanged;
		Apply("start");
	}

	private static void OnAccentChanged(object? sender, EventArgs e) => Apply("accent");

	private static void Apply(string why)
	{
		try
		{
			ApplyCore(why);
		}
		catch (Exception ex)
		{
			// an icon that can't be made or set leaves the one shown; never a crash over a picture
			_log?.LogWarning(ex, "[tube] the window's icon could not follow the accent ({Why})", why);
		}

		Changed?.Invoke(null, EventArgs.Empty);
	}

	private static void ApplyCore(string why)
	{
		if (_window is not { } window || _folder is not { } folder)
		{
			return;
		}

		var glow = AccentTheme.TubeGlow;
		var ticket = ++_wanted;
		if (glow == TubeTint.Source)
		{
			SetIcon(window, DefaultIcon, glow, why, "shipped");
			return;
		}

		var source = Path.Combine(AppContext.BaseDirectory, "Assets", "Nixie.ico");
		var sourceBytes = File.ReadAllBytes(source);
		var path = Path.Combine(folder, TubeTint.CacheName(glow, sourceBytes));
		if (File.Exists(path))
		{
			SetIcon(window, path, glow, why, "saved copy");
			return;
		}

		var queue = window.DispatcherQueue;
		_ = Task.Run(() =>
		{
			var watch = Stopwatch.StartNew();
			try
			{
				var bytes = TubeTint.RecolorIco(sourceBytes, glow);
				Directory.CreateDirectory(folder);
				var part = path + ".part";
				File.WriteAllBytes(part, bytes);
				File.Move(part, path, overwrite: true);
				Prune(folder, path);
				var ms = watch.ElapsedMilliseconds;
				queue.TryEnqueue(() =>
				{
					if (ticket == _wanted)
					{
						SetIcon(window, path, glow, why, $"made in {ms} ms");
						Changed?.Invoke(null, EventArgs.Empty);
					}
				});
			}
			catch (Exception ex)
			{
				_log?.LogWarning(ex, "[tube] the window's icon in {Glow} could not be made; it keeps the one it has", glow.Hex);
			}
		});
	}

	private static void SetIcon(WindowEx window, string path, Rgb glow, string why, string how)
	{
		window.AppWindow.SetIcon(path);
		CurrentIcon = path;
		CurrentGlow = glow;
		_log?.LogInformation("[tube] the window's icon glows {Glow} ({Why}, {How})", glow.Hex, why, how);
	}

	// the icons of an older logo or recoloring go, and the oldest beyond KeepAtMost
	private static void Prune(string folder, string keep)
	{
		try
		{
			// "Nixie-RRGGBB", then the source's fingerprint and the version: the part every current icon's name ends with
			var suffix = Path.GetFileName(keep)["Nixie-RRGGBB".Length..];
			var files = new DirectoryInfo(folder).GetFiles("Nixie-*.ico").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
			var kept = 0;
			foreach (var file in files)
			{
				var current = file.FullName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
				if (string.Equals(file.FullName, keep, StringComparison.OrdinalIgnoreCase) || (current && ++kept < KeepAtMost))
				{
					continue;
				}

				file.Delete();
			}
		}
		catch (Exception ex)
		{
			_log?.LogDebug(ex, "[tube] old icons could not be cleared");
		}
	}

	private static readonly Dictionary<(int Size, Rgb Glow), byte[]> _pictures = [];

	/// <summary>
	/// The tube as a picture (Assets\Nixie-<paramref name="size"/>.png) in the glow shown now, for an in-app logo. Small and
	/// made on the UI thread (a 32 px tube is about a thousand pixels); the pixels are kept per size and color.
	/// </summary>
	public static ImageSource? Picture(int size)
	{
		try
		{
			var glow = AccentTheme.TubeGlow;
			if (!_pictures.TryGetValue((size, glow), out var bgra))
			{
				var file = Path.Combine(AppContext.BaseDirectory, "Assets", $"Nixie-{size}.png");
				var (w, h, rgba) = MiniPng.Decode(File.ReadAllBytes(file));
				if (w != size || h != size)
				{
					throw new InvalidDataException($"Nixie-{size}.png is {w}x{h}");
				}

				TubeTint.Recolor(rgba, glow);
				bgra = PremultipliedBgra(rgba);
				_pictures[(size, glow)] = bgra;
			}

			var bitmap = new WriteableBitmap(size, size);
			bgra.CopyTo(0, bitmap.PixelBuffer, 0, bgra.Length);
			bitmap.Invalidate();
			return bitmap;
		}
		catch (Exception ex)
		{
			_log?.LogWarning(ex, "[tube] the {Size} px logo picture could not be made", size);
			return null;
		}
	}

	/// <summary>Straight RGBA as the premultiplied BGRA a WriteableBitmap holds.</summary>
	internal static byte[] PremultipliedBgra(byte[] rgba)
	{
		var bgra = new byte[rgba.Length];
		for (var i = 0; i + 3 < rgba.Length; i += 4)
		{
			var a = rgba[i + 3];
			bgra[i] = (byte)((rgba[i + 2] * a + 127) / 255);
			bgra[i + 1] = (byte)((rgba[i + 1] * a + 127) / 255);
			bgra[i + 2] = (byte)((rgba[i] * a + 127) / 255);
			bgra[i + 3] = a;
		}

		return bgra;
	}

	/// <summary>The logo picture's size for an element <paramref name="dip"/> wide at <paramref name="scale"/>: the smallest drawn size that covers it.</summary>
	public static int SizeFor(double dip, double scale)
	{
		var px = dip * Math.Max(1, scale);
		foreach (var size in new[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 })
		{
			if (size >= px - 0.5)
			{
				return size;
			}
		}

		return 256;
	}
}
