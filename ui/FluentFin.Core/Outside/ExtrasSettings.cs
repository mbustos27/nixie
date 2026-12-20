using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;

namespace FluentFin.Core.Outside;

/// <summary>
/// Nixie 1.19 (social, extras): Settings for TVmaze, AniList and MDBList. One switch each, every one off; one plain line each that says which
/// site it contacts from this PC. The MDBList key is kept encrypted for this Windows user and is never shown again: the box is empty after a
/// save and the page says "Key kept". Turning a switch off clears what that site gave.
/// </summary>
public sealed partial class ExtrasSettingsViewModel(ILocalSettingsService settings) : ObservableObject
{
	public string TvMazeLine => ExtraText.Line(ExtraSource.TvMaze);

	public string AniListLine => ExtraText.Line(ExtraSource.AniList);

	public string MdbListLine => ExtraText.Line(ExtraSource.MdbList);

	/// <summary>Raised when a switch changes (the page of lists reads again or drops what it showed).</summary>
	public event Action<ExtraSource>? SwitchChanged;

	public bool TvMaze { get => settings.ReadSetting(SettingKeys.ExtraTvMaze); set => Set(SettingKeys.ExtraTvMaze, value, ExtraSource.TvMaze); }

	public bool AniList { get => settings.ReadSetting(SettingKeys.ExtraAniList); set => Set(SettingKeys.ExtraAniList, value, ExtraSource.AniList); }

	public bool MdbList { get => settings.ReadSetting(SettingKeys.ExtraMdbList); set => Set(SettingKeys.ExtraMdbList, value, ExtraSource.MdbList); }

	public string MdbListList
	{
		get => settings.ReadSetting(SettingKeys.MdbListList);
		set
		{
			var clean = (value ?? "").Trim();
			if (clean != MdbListList)
			{
				settings.SaveSetting(SettingKeys.MdbListList, clean);
				OnPropertyChanged();
			}
		}
	}

	[ObservableProperty]
	public partial string KeyEntry { get; set; } = "";

	[ObservableProperty]
	public partial string KeyMessage { get; set; } = "";

	public bool HasKey => ReadKey() is not null;

	private void Set(Key<bool> key, bool value, ExtraSource source)
	{
		if (settings.ReadSetting(key) != value)
		{
			settings.SaveSetting(key, value);
			OnPropertyChanged(source.ToString());
			SwitchChanged?.Invoke(source);
		}
	}

	/// <summary>The kept key, for the one request that needs it; null when none (or another Windows user's).</summary>
	public string? ReadKey()
	{
		if (!OperatingSystem.IsWindows() || settings.ReadSettingRaw(SettingKeys.MdbListKey.Name) is not { } node)
		{
			return null;
		}

		try
		{
			var bytes = node.Deserialize<byte[]>();
			return bytes is { Length: > 0 } && bytes.Unprotect(settings.GetEntropyBytes()).Trim() is { Length: > 0 } key ? key : null;
		}
		catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or System.Security.Cryptography.CryptographicException)
		{
			return null;
		}
	}

	[RelayCommand]
	private void SaveKey()
	{
		var key = KeyEntry.Trim();
		KeyEntry = "";
		if (key.Length == 0)
		{
			KeyMessage = "Paste your MDBList key first.";
			return;
		}

		if (key.Length > 128 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
		{
			KeyMessage = "That doesn't look like an MDBList key.";
			return;
		}

		if (!OperatingSystem.IsWindows())
		{
			KeyMessage = "Keeping a key needs Windows.";
			return;
		}

		settings.SaveSetting(SettingKeys.MdbListKey.Name, key.Protect(settings.GetEntropyBytes()));
		KeyMessage = "Key kept on this PC.";
		OnPropertyChanged(nameof(HasKey));
		SwitchChanged?.Invoke(ExtraSource.MdbList);
	}

	[RelayCommand]
	private void RemoveKey()
	{
		settings.SaveSetting<byte[]?>(SettingKeys.MdbListKey.Name, null);
		KeyMessage = "Key removed.";
		OnPropertyChanged(nameof(HasKey));
		SwitchChanged?.Invoke(ExtraSource.MdbList);
	}
}
