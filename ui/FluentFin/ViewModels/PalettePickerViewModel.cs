using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Theming;
using FluentFin.Services;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.ViewModels;

/// <summary>
/// Nixie 1.14: Settings &gt; Appearance &gt; Palette: the active theme's palettes (<see cref="ThemePalettes"/>), the one shown marked.
/// A pick applies at once and is saved for the theme shown (<see cref="PaletteTheme.Choose"/>); a theme switch shows that theme's
/// palettes and its pick. While attached it follows <see cref="PaletteTheme.Changed"/>. The chips show the side the app is drawn
/// in (<see cref="SetLight"/>).
/// </summary>
public sealed partial class PalettePickerViewModel : ObservableObject
{
	private readonly Action<ThemePalette> _choose;
	private readonly Func<ThemePalette> _current;
	private readonly Func<ThemePaletteSet> _set;
	private bool _syncing;
	private bool _attached;
	private bool _light;

	public PalettePickerViewModel()
		: this(PaletteTheme.Choose, () => PaletteTheme.Current, () => PaletteTheme.CurrentSet)
	{
	}

	/// <summary>For tests: what a pick does, the palette shown, and the active theme's palettes.</summary>
	public PalettePickerViewModel(Action<ThemePalette> choose, Func<ThemePalette> current, Func<ThemePaletteSet> set)
	{
		_choose = choose;
		_current = current;
		_set = set;
		Sync();
	}

	/// <summary>The palettes of the theme shown, its own first.</summary>
	[ObservableProperty]
	public partial IReadOnlyList<PaletteOption> Options { get; set; } = [];

	[ObservableProperty]
	public partial PaletteOption? Selected { get; set; }

	/// <summary>The line under the heading, naming the theme whose palette this is.</summary>
	[ObservableProperty]
	public partial string Description { get; set; } = "";

	/// <summary>The theme whose palettes are listed.</summary>
	public string? ThemeId { get; private set; }

	partial void OnSelectedChanged(PaletteOption? value)
	{
		if (_syncing || value is null || value.Palette == _current())
		{
			return;
		}

		_choose(value.Palette);
		Sync();
	}

	/// <summary>Follows the palette (a theme switch shows that theme's) while the page is shown.</summary>
	public void Attach()
	{
		if (!_attached)
		{
			_attached = true;
			PaletteTheme.Changed += OnPaletteChanged;
		}

		Sync();
	}

	/// <summary>Stops following (the page went).</summary>
	public void Detach()
	{
		if (_attached)
		{
			_attached = false;
			PaletteTheme.Changed -= OnPaletteChanged;
		}
	}

	private void OnPaletteChanged(object? sender, EventArgs e) => Sync();

	/// <summary>The chips in the light side's colors (or the dark side's).</summary>
	public void SetLight(bool light)
	{
		if (_light == light)
		{
			return;
		}

		_light = light;
		foreach (var option in Options)
		{
			option.SetLight(light);
		}
	}

	/// <summary>Lists the active theme's palettes (again only when the theme changed), selects the one shown and names the theme.</summary>
	public void Sync()
	{
		var set = _set();
		var current = _current();
		_syncing = true;
		try
		{
			if (ThemeId != set.ThemeId || Options.Count == 0)
			{
				ThemeId = set.ThemeId;
				Options = [.. set.All.Select(p => new PaletteOption(set, p, _light))];
			}

			Selected = Options.FirstOrDefault(o => o.Palette == current) ?? Options[0];
		}
		finally
		{
			_syncing = false;
		}

		Description = DescriptionFor(set.ThemeName);
	}

	/// <summary>The line under the heading.</summary>
	public static string DescriptionFor(string themeName) =>
		$"Colors the backgrounds, panels, glass and borders. Pictures, the player and the accent color stay as they are. Each theme keeps its own: this is {themeName}'s.";
}

/// <summary>One palette in the picker: its name (what Narrator reads), its sentence, and its chip's two colors on the side shown.</summary>
public sealed partial class PaletteOption : ObservableObject
{
	private readonly ThemePaletteSet _set;

	public PaletteOption(ThemePaletteSet set, ThemePalette palette, bool light)
	{
		_set = set;
		Palette = palette;
		SetLight(light);
	}

	public ThemePalette Palette { get; }

	public string Name => Palette.Name;

	public string Description => Palette.Description;

	private Rgb _ground, _surface;
	private Brush? _groundBrush, _surfaceBrush;

	/// <summary>The chip's ground: the theme's page ground in this palette (made when first drawn).</summary>
	public Brush Ground => _groundBrush ??= new SolidColorBrush(Windows.UI.Color.FromArgb(255, _ground.R, _ground.G, _ground.B));

	/// <summary>The chip's inset: a surface on that ground in this palette.</summary>
	public Brush Surface => _surfaceBrush ??= new SolidColorBrush(Windows.UI.Color.FromArgb(255, _surface.R, _surface.G, _surface.B));

	/// <summary>The chip's two colors on the side shown ("#RRGGBB"; the tests' and the harness's).</summary>
	public (string Ground, string Surface) Hexes => (_ground.Hex, _surface.Hex);

	internal void SetLight(bool light)
	{
		(_ground, _surface) = _set.Swatch(Palette, light);
		if (_groundBrush is not null || _surfaceBrush is not null)
		{
			_groundBrush = _surfaceBrush = null;
			OnPropertyChanged(nameof(Ground));
			OnPropertyChanged(nameof(Surface));
		}

		OnPropertyChanged(nameof(Hexes));
	}

	public override string ToString() => Name;
}
