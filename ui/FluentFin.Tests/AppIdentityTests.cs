using System.Reflection;
using System.Xml.Linq;
using FluentFin.Core;

namespace FluentFin.Tests;

/// <summary>Nixie (formerly Seaglass and FluentFin MPV): the name a person or a Jellyfin server sees.</summary>
public sealed class AppIdentityTests
{
	private static readonly Assembly App = typeof(FluentFin.App).Assembly;

	[Fact]
	public void TheAppIsNixieExe()
	{
		Assert.Equal("Nixie", App.GetName().Name);
		Assert.Equal("Nixie.dll", Path.GetFileName(App.Location));
		Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "Nixie.exe")) || File.Exists(Path.Combine(Path.GetDirectoryName(App.Location)!, "Nixie.exe")));
	}

	[Fact]
	public void PropertiesDetails_SayNixie()
	{
		Assert.Equal("Nixie", App.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company);
		Assert.Equal("Nixie", App.GetCustomAttribute<AssemblyProductAttribute>()?.Product);
		Assert.Equal("Nixie", App.GetCustomAttribute<AssemblyTitleAttribute>()?.Title);
		Assert.StartsWith("Nixie, ", App.GetCustomAttribute<AssemblyDescriptionAttribute>()?.Description);
		Assert.StartsWith("Copyright (c) Nixie contributors", App.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright);
	}

	[Fact]
	public void TheJellyfinClientIsNixie()
	{
		Assert.Equal("Nixie", AppIdentity.ClientName);
		Assert.Equal("Nixie", AppIdentity.Name);
	}

	[Fact]
	public void TheManifestSaysNixie()
	{
		var root = XDocument.Load(FindUp(Path.Combine("ui", "FluentFin", "Package.appxmanifest"))).Root!;
		Assert.Equal("Nixie", root.Descendants().Single(e => e.Name.LocalName == "DisplayName").Value);
		Assert.Equal("Nixie", root.Descendants().Single(e => e.Name.LocalName == "VisualElements").Attribute("DisplayName")?.Value);
		Assert.StartsWith("Nixie (formerly Seaglass and FluentFin MPV", root.Descendants().Single(e => e.Name.LocalName == "PublisherDisplayName").Value);
	}

	[Fact]
	public void TheWindow_IsCalledNixie_AndShowsItsIcon()
	{
		var xaml = File.ReadAllText(FindUp(Path.Combine("ui", "FluentFin", "MainWindow.xaml")));
		var code = File.ReadAllText(FindUp(Path.Combine("ui", "FluentFin", "MainWindow.xaml.cs")));
		Assert.Contains("Title=\"Nixie\"", xaml);
		Assert.Contains("AppWindow.SetIcon(\"Assets/Nixie.ico\")", code);
		Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(App.Location)!, "Assets", "Nixie.ico")), "Assets\\Nixie.ico is copied to the output");
		// 1.13 brand: then, before the window shows, the icon follows the accent (AppTube), after AccentTheme knows the choice
		var app = File.ReadAllText(FindUp(Path.Combine("ui", "FluentFin", "App.xaml.cs")));
		var accent = app.IndexOf("AccentTheme.Attach(", StringComparison.Ordinal);
		var call = System.Text.RegularExpressions.Regex.Match(app, @"^[ \t]*Services\.AppTube\.Attach\(MainWindow", System.Text.RegularExpressions.RegexOptions.Multiline);
		var tube = call.Success ? call.Index : -1; // a line of code, not a comment
		Assert.True(accent > 0 && tube > accent, "AppTube.Attach comes after AccentTheme.Attach");
		Assert.True(tube < app.IndexOf("ActivateAsync", tube, StringComparison.Ordinal), "and before the window is shown");
		Assert.Equal("Assets/Nixie.ico", FluentFin.Services.AppTube.DefaultIcon);
		// and About's logo is made from the tube's drawn sizes, copied beside it (a missing one left About's icon empty)
		foreach (var size in new[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 })
		{
			Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(App.Location)!, "Assets", $"Nixie-{size}.png")), $"Assets\\Nixie-{size}.png is copied to the output");
		}
	}

	[Fact]
	public void StartUpMessages_SayNixie()
	{
		Assert.Equal("Nixie could not start", FluentFin.App.CouldNotStart);
		Assert.Equal("Nixie-startup-crash.txt", FluentFin.App.StartupCrashFile);
	}

	[Theory]
	[InlineData("Seaglass")]
	[InlineData("FluentFin MPV")]
	public void AFailedDataCopy_NamesTheOldApp(string oldApp)
	{
		var (title, text) = FluentFin.App.LegacyCopyFailedMessage(oldApp);

		Assert.Equal("Nixie could not copy your data", title);
		Assert.Contains($"couldn't copy the data from {oldApp}", text);
		Assert.Contains("Nothing is lost", text);
	}

	[Fact]
	public void TheThemeVariable_IsReadThroughAppIdentity_SoNixieThemeAndSeaglassThemeBothWork()
	{
		var code = File.ReadAllText(FindUp(Path.Combine("ui", "FluentFin", "App.xaml.cs")));

		Assert.DoesNotContain("GetEnvironmentVariable(\"SEAGLASS_", code);
		Assert.Equal(2, code.Split("AppIdentity.ReadEnvironment(\"THEME\")").Length - 1);
	}

	[Fact]
	public void TheFullScreenVariable_IsReadThroughAppIdentity_SoNixieFullscreenAndSeaglassFullscreenBothWork()
	{
		// 1.2.0 merge: the player stream's cloak read SEAGLASS_FULLSCREEN itself, so NIXIE_FULLSCREEN did nothing
		var code = File.ReadAllText(FindUp(Path.Combine("ui", "FluentFin.Core", "Mpv", "FullScreenCloak.cs")));

		Assert.DoesNotContain("GetEnvironmentVariable(\"SEAGLASS_", code);
		Assert.Contains("AppIdentity.ReadEnvironment(\"FULLSCREEN\")", code);
	}

	[Theory]
	[InlineData(16)]
	[InlineData(20)]
	[InlineData(24)]
	[InlineData(32)]
	[InlineData(40)]
	[InlineData(48)]
	[InlineData(64)]
	[InlineData(256)]
	public void TheIconHasEverySize(int size)
	{
		Assert.Contains(size, IcoEntries().Select(e => e.Size));
		Assert.True(File.Exists(FindUp(Path.Combine("ui", "FluentFin", "Assets", $"Nixie-{size}.png"))));
	}

	// 1.12.2 (the owner's 2026-12-06 logo, briefs\1122-logo-brief.md): the .ico holds exactly the eight sizes Windows
	// asks for, each a PNG of the size its entry says, and the 128 px PNG stays beside it
	[Fact]
	public void TheIcon_HoldsTheEightSizes_EachAPngOfItsSize()
	{
		var entries = IcoEntries();

		Assert.Equal(new[] { 16, 20, 24, 32, 40, 48, 64, 256 }, entries.Select(e => e.Size).Order());
		foreach (var (size, png) in entries)
		{
			Assert.True(png.AsSpan(0, 8).SequenceEqual(PngSignature), $"the {size} px entry is a PNG");
			Assert.Equal(size, PngWidth(png));
			Assert.Equal(size, PngHeight(png));
		}
		Assert.True(File.Exists(FindUp(Path.Combine("ui", "FluentFin", "Assets", "Nixie-128.png"))));
	}

	// 1.12.2: the burgundy play-triangle logo (1.0 to 1.12.1) is gone from every asset, the .ico's entries included.
	// These are the SHA-256s of its files as 1.12.1 shipped them.
	private static readonly HashSet<string> OldLogo =
	[
		"0608ff75274175b3512e84f533961ca0c939205023e6aaec4fb98c033767ba23", // Square44x44Logo.scale-150.png
		"0a0f1b4ee37954226b702927b5716334bf65cfad88c05660d1e0ff2eab1c2488", // Square44x44Logo.scale-125.png
		"1010f3532a0243ae16dd993cb5659ab5aa27efc088d1e1d5df37d0660d7487a4", // Nixie-16.png
		"13cc6a0f7b9ba11cd47175135759b7e4f233d46ab442433cd64317de8b19e2ff", // Nixie-64.png
		"1bb8ac0876ec072ed3cdb3877da7a3235d6dd43f479e1a2c67a80ae039dfc62f", // Nixie-24.png and the 24 px Square44x44Logos
		"3b57876dbb3bb3b16434f30083c20adff20b6c2cea6cb6b794ff601c58c60b6f", // Nixie-40.png
		"9a3fc96d73171877734e0786e4bc89b71edeb2999b60290ffd1275ba9078ca49", // Nixie-32.png and the 32 px Square44x44Logos
		"c2f7106e9932e7e4b4694a9eced87444476a48d1bdfabbb85a6ea6d1e3736e22", // StoreLogo.scale-150.png
		"cf25f2a5cee55c00a02412339d4ba6defbc7e76060d6542bc662ef565e2038c7", // Nixie.ico
		"d38bdc725d1524c6da95845c01e9c28889e38169d3dc04e6b12ef1d282d8cbe6", // Nixie-20.png
		"e11455763d395274ec2e3c4e47be39dd34b9d53052ff5eb5bc7497c3049d6a43", // Nixie-128.png
		"e6d5da13fdf6780a43762b11bff728ce8cb6c0383f36d4ce6927a33c7f359ce0", // Nixie-256.png
		"e7450b4bac86f4baf7c1e720d184a2fc6fe924b40890b38f38524e00dcdbbb05", // StoreLogo.scale-125.png
		"f75198fe003b9779aae7773028e857c178befbbf18e6c771a06e022686d666a1", // Nixie-48.png
	];

	// 1.13 brand: the navy plate (1.12.2 to 1.12.5) became warm charcoal on every asset. Its files as 1.12.5 shipped them.
	private static readonly HashSet<string> NavyPlate =
	[
		"55df96caee3115ccd2a0cb5c50cba229ca51a0913dcac3866e963cf8f29fd9a1", // Nixie-128.png
		"fd2d29a0cb054ad18565552a1d89c717d1f2117d62cb353bd17fec90f29c13bb", // Nixie-16.png
		"e9dcad8ec39e1d13007f7082bf838c77cddd3a1cacb01c8b0921c56f9ec9d7f4", // Nixie-20.png
		"cba60ae532c41534fd6afc1dd67acb2226de1749f4ab2f8cf31900921352878e", // Nixie-24.png and the 24 px Square44x44Logos
		"4ebe1b58c6ce1ea3af26102ed60483331f1073e2f427a7750d6d408e3c30ebc6", // Nixie-256.png
		"393b944cac1b6556f0f06d728fdb389f95fedd77aff969d23fb08241ea785b6c", // Nixie-32.png and the 32 px Square44x44Logos
		"316fc48125b258994897e446f04fe754c3478ac012c6ee3eb6854fc66f4e87af", // Nixie-40.png
		"2a55098a5fb0d3ad8da1bb93094733c4a20615f116a00fa15c41248cf0327ab7", // Nixie-48.png
		"98820f321f713dc495a558f258c333f31e5077eb3584c3187acef6a228f91e2f", // Nixie-64.png
		"782f77119e107100dd928ef91254396b7fec9b33cf8eb99024ab0ff21acc410d", // Nixie.ico
		"059425433dbff11dc213d1a682100eba7385be9242c14a0e33b0fa1d4cfa02d7", // Square44x44Logo.scale-125.png
		"33d89a14b56bea318e4d3e7885538268ceec8c69854b8ef04c6324a55c813be9", // Square44x44Logo.scale-150.png
		"e48113c9dcbfaa6793ade9d7c3fc93c4164b89982ddb7ec64ee70e7644730d0f", // StoreLogo.scale-125.png
		"1fce93ac028a907c58b2ee1e33c91f04dd2a1a29e914b2d55e5b27a21825b1c8", // StoreLogo.scale-150.png
	];

	[Fact]
	public void NoAsset_IsTheNavyPlate_EveryOneIsWarmCharcoal()
	{
		var assets = Path.GetDirectoryName(FindUp(Path.Combine("ui", "FluentFin", "Assets", "Nixie.ico")))!;
		foreach (var file in Directory.GetFiles(assets, "*.png").Concat(Directory.GetFiles(assets, "*.ico")))
		{
			Assert.False(NavyPlate.Contains(Sha256(File.ReadAllBytes(file))), $"{Path.GetFileName(file)} is still on the navy plate");
		}

		foreach (var (size, png) in IcoEntries())
		{
			// the plate's middle, a little below the top edge: warm (red over blue), where the navy was blue over red
			var (w, _, rgba) = FluentFin.Core.Theming.MiniPng.Decode(png);
			var o = (Math.Max(1, size / 32) * w + w / 2) * 4;
			Assert.True(rgba[o] >= rgba[o + 2], $"the .ico's {size} px plate is #{rgba[o]:X2}{rgba[o + 1]:X2}{rgba[o + 2]:X2}, not warm");
		}
	}

	[Fact]
	public void NoAsset_IsTheOldBurgundyLogo()
	{
		var assets = Path.GetDirectoryName(FindUp(Path.Combine("ui", "FluentFin", "Assets", "Nixie.ico")))!;
		var files = Directory.GetFiles(assets, "*.png").Concat(Directory.GetFiles(assets, "*.ico")).ToList();
		Assert.True(files.Count >= 20, $"the logo's files are all found ({files.Count})");

		foreach (var file in files)
		{
			Assert.DoesNotContain(Sha256(File.ReadAllBytes(file)), OldLogo);
		}
		foreach (var (size, png) in IcoEntries())
		{
			Assert.False(OldLogo.Contains(Sha256(png)), $"the .ico's {size} px entry is the old logo");
		}
	}

	private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

	private static int PngWidth(byte[] png) => System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4));

	private static int PngHeight(byte[] png) => System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4));

	private static string Sha256(byte[] data) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data));

	/// <summary>The .ico's entries: the size its directory gives (0 is 256) and the image's bytes.</summary>
	private static List<(int Size, byte[] Png)> IcoEntries()
	{
		var ico = File.ReadAllBytes(FindUp(Path.Combine("ui", "FluentFin", "Assets", "Nixie.ico")));
		var count = BitConverter.ToUInt16(ico, 4);
		return Enumerable.Range(0, count).Select(i =>
		{
			var entry = 6 + 16 * i;
			var length = (int)BitConverter.ToUInt32(ico, entry + 8);
			var offset = (int)BitConverter.ToUInt32(ico, entry + 12);
			return (ico[entry] is 0 ? 256 : (int)ico[entry], ico.AsSpan(offset, length).ToArray());
		}).ToList();
	}

	[Fact]
	public void TheIconFilesStaySmall()
	{
		var assets = Path.GetDirectoryName(FindUp(Path.Combine("ui", "FluentFin", "Assets", "Nixie.ico")))!;
		Assert.True(new FileInfo(Path.Combine(assets, "Nixie.ico")).Length < 150_000, "Nixie.ico under 150 KB");
		foreach (var png in Directory.GetFiles(assets, "Nixie-*.png"))
		{
			Assert.True(new FileInfo(png).Length < 80_000, $"{Path.GetFileName(png)} under 80 KB");
		}
	}

	private static string FindUp(string relative)
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			var candidate = Path.Combine(dir.FullName, relative);
			if (File.Exists(candidate))
			{
				return candidate;
			}
		}

		throw new FileNotFoundException(relative);
	}
}
