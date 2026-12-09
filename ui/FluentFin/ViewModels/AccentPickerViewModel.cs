using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Theming;
using FluentFin.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.ViewModels;

/// <summary>
/// Nixie 1.13: Settings &gt; Appearance &gt; Accent color: the nine choices (<see cref="AccentChoices"/>), the active theme's
/// marked. A pick applies at once and is saved for the theme shown (<see cref="AccentTheme.Choose"/>); a theme switch shows
/// that theme's choice. While attached it follows <see cref="AccentTheme.Changed"/>.
/// </summary>
public sealed partial class AccentPickerViewModel : ObservableObject
{
	private readonly Action<AccentChoice> _choose;
	private readonly Func<AccentChoice> _current;
	private readonly Func<string> _themeName;
	private bool _syncing;
	private bool _attached;

	public AccentPickerViewModel()
		: this(AccentTheme.Choose, () => AccentTheme.Current, ActiveThemeName)
	{
	}

	/// <summary>For tests: what a pick does, the choice shown, and the active theme's name.</summary>
	public AccentPickerViewModel(Action<AccentChoice> choose, Func<AccentChoice> current, Func<string> themeName)
	{
		_choose = choose;
		_current = current;
		_themeName = themeName;
		Options = [.. AccentChoices.All.Select(c => new AccentOption(c))];
		Sync();
	}

	public IReadOnlyList<AccentOption> Options { get; }

	[ObservableProperty]
	public partial AccentOption? Selected { get; set; }

	/// <summary>The line under the heading, naming the theme whose colour this is.</summary>
	[ObservableProperty]
	public partial string Description { get; set; } = "";

	partial void OnSelectedChanged(AccentOption? value)
	{
		if (_syncing || value is null || value.Choice == _current())
		{
			return;
		}

		_choose(value.Choice);
		Sync();
	}

	/// <summary>Follows the accent (a theme switch shows that theme's choice) while the page is shown.</summary>
	public void Attach()
	{
		if (!_attached)
		{
			_attached = true;
			AccentTheme.Changed += OnAccentChanged;
		}

		Sync();
	}

	/// <summary>Stops following (the page went).</summary>
	public void Detach()
	{
		if (_attached)
		{
			_attached = false;
			AccentTheme.Changed -= OnAccentChanged;
		}
	}

	private void OnAccentChanged(object? sender, EventArgs e) => Sync();

	/// <summary>Selects the choice shown now and names its theme.</summary>
	public void Sync()
	{
		var current = _current();
		_syncing = true;
		try
		{
			Selected = Options.FirstOrDefault(o => o.Choice == current) ?? Options[0];
		}
		finally
		{
			_syncing = false;
		}

		Description = DescriptionFor(_themeName());
	}

	/// <summary>The line under the heading.</summary>
	public static string DescriptionFor(string themeName) =>
		$"Colors Play, the player's controls, progress, picked tabs, toggles and links. Each theme keeps its own: this is {themeName}'s.";

	private static string ActiveThemeName()
	{
		try
		{
			return App.GetService<ThemeService>().Active?.DisplayName ?? "this theme";
		}
		catch (Exception)
		{
			return "this theme";
		}
	}
}

/// <summary>One choice in the accent picker: its name (what Narrator reads) and its swatch.</summary>
public sealed class AccentOption(AccentChoice choice)
{
	public AccentChoice Choice { get; } = choice;

	public string Name => Choice.Name;

	private Brush? _swatch;

	/// <summary>The swatch's own colour (made when first drawn); null for the theme's own (drawn with NixieThemeOwnAccentBrush).</summary>
	public Brush? Swatch => Choice.Color is { } c ? _swatch ??= new SolidColorBrush(Windows.UI.Color.FromArgb(255, c.R, c.G, c.B)) : null;

	public Visibility SwatchVisibility => Choice.IsThemeOwn ? Visibility.Collapsed : Visibility.Visible;

	public Visibility ThemeOwnVisibility => Choice.IsThemeOwn ? Visibility.Visible : Visibility.Collapsed;

	public override string ToString() => Name;
}
