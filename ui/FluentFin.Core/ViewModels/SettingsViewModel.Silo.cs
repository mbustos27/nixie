using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.21 (Silo, your way): Settings &gt; Audio and subtitles on a native Silo sign-in. Each setting is this PC's own choice, else the Silo
/// profile's, else Nixie's default (<see cref="SiloProfileSettings.Resolve"/>), and says which. A pick stays on this PC; Save to Silo profile
/// sends this PC's choices to the profile, and "Use profile's" drops one of them.
/// </summary>
public partial class SettingsViewModel
{
	private SiloResolvedSettings? _siloNow;
	private (ISiloProfileSettings Silo, string Profile)? _siloPage; // whose settings the page shows: a pick is theirs, whoever is signed in by its write
	private List<LanguageChoice> _siloLanguages = [];

	private ISiloProfileSettings? SiloProfile => SiloProfileSettingsOf.Client(jellyfinClient);

	/// <summary>On a native Silo sign-in: the Silo profile card and each setting's source show.</summary>
	[ObservableProperty]
	public partial bool ShowsSiloProfile { get; private set; }

	/// <summary>Where each value comes from, for the line under its name ("" on a Jellyfin server).</summary>
	[ObservableProperty]
	public partial string AudioLanguageSource { get; private set; } = "";

	[ObservableProperty]
	public partial string SubtitleLanguageSource { get; private set; } = "";

	[ObservableProperty]
	public partial string SubtitleModeSource { get; private set; } = "";

	[ObservableProperty]
	public partial string NextEpisodeSource { get; private set; } = "";

	/// <summary>The setting is this PC's own choice: its "Use profile's" shows.</summary>
	[ObservableProperty]
	public partial bool AudioLanguageIsThisPc { get; private set; }

	[ObservableProperty]
	public partial bool SubtitleLanguageIsThisPc { get; private set; }

	[ObservableProperty]
	public partial bool SubtitleModeIsThisPc { get; private set; }

	[ObservableProperty]
	public partial bool NextEpisodeIsThisPc { get; private set; }

	/// <summary>The Silo profile card's line: what differs, or what the last save came to.</summary>
	[ObservableProperty]
	public partial string SiloProfileNote { get; private set; } = "";

	/// <summary>This PC has choices of its own to send, and no save is under way.</summary>
	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(SaveToSiloProfileCommand))]
	public partial bool CanSaveToSiloProfile { get; private set; }

	/// <summary>The words under a setting for where its value comes from.</summary>
	public static string SourceWords(SiloSettingOrigin origin) => origin switch
	{
		SiloSettingOrigin.ThisPc => "Only on this PC.",
		SiloSettingOrigin.Silo => "From your Silo profile.",
		SiloSettingOrigin.SiloDefault => "Silo's default.",
		SiloSettingOrigin.SiloDevice => "Set on Silo for this device only.",
		SiloSettingOrigin.SavedCopy => "From your Silo profile, as last read.",
		_ => $"{AppIdentity.Name}'s default.",
	};

	/// <summary>The Silo profile card's line for <paramref name="count"/> choices of this PC's.</summary>
	public static string ProfileWords(int count, bool read) => (read ? "" : "Silo couldn't be read just now, so its last known settings are shown. ") + count switch
	{
		0 => "Every setting here follows your Silo profile. A change stays on this PC until you save it to the profile.",
		1 => "1 setting here is only on this PC. Save it to your Silo profile and your other Silo apps follow it too.",
		_ => $"{count} settings here are only on this PC. Save them to your Silo profile and your other Silo apps follow them too.",
	};

	private async Task<LoadOutcome> LoadSiloPreferences(ISiloProfileSettings silo)
	{
		var user = SessionInfo.CurrentUser?.Id;
		_siloLanguages = await LanguagesOf(jellyfinClient.GetCultures());

		// what was read last shows at once, and Silo's answer replaces it (design rule 1); with none yet, the answer is waited for
		if (silo.KeptProfileSettings(copyIsFresh: false) is { } kept && Origins(kept).Any(x => x is SiloSettingOrigin.SavedCopy or SiloSettingOrigin.SiloDefault or SiloSettingOrigin.SiloDevice))
		{
			ShowSiloPreferences(user, kept, "");
			SiloRead = ReadSiloPreferences(silo, user);
			return LoadOutcome.Loaded;
		}

		if (await silo.ReadProfileSettingsAsync() is not { } now)
		{
			return LoadMessages.CouldNotLoad("your playback preferences");
		}

		ShowSiloPreferences(user, now, null);
		return LoadOutcome.Loaded;
	}

	/// <summary>Silo's answer on its way to a page that already shows the copy; for tests.</summary>
	internal Task SiloRead { get; private set; } = Task.CompletedTask;

	private async Task ReadSiloPreferences(ISiloProfileSettings silo, Guid? user)
	{
		try
		{
			if (await silo.ReadProfileSettingsAsync() is not { } now)
			{
				return;
			}

			await _saving.WaitAsync(); // not in the middle of a Save to Silo profile
			try
			{
				if (_loadedUserId == user && SessionInfo.CurrentUser?.Id == user && PlaybackPreferences.IsLoaded)
				{
					ShowSiloPreferences(user, silo.KeptProfileSettings(now.Read) ?? now, null); // with every pick made meanwhile, written or not
				}
			}
			finally
			{
				_saving.Release();
			}
		}
		catch (Exception)
		{
			// the copy stays shown, and says it is one
		}
	}

	// note: null for the card's own words, else what to say instead
	private void ShowSiloPreferences(Guid? user, SiloResolvedSettings now, string? note)
	{
		_siloPage = SiloProfile is { ProfileKey: { } profile } silo ? (silo, profile) : null;
		ShowPreferences(user, now.ToConfiguration(), _siloLanguages);
		ShowSiloSources(now, note);
	}

	private void ShowSiloSources(SiloResolvedSettings? now, string? note = null)
	{
		_siloNow = now;
		_siloPage = now is null ? null : _siloPage;
		ShowsSiloProfile = now is not null;
		AudioLanguageSource = now is null ? "" : SourceWords(now.AudioLanguage);
		SubtitleLanguageSource = now is null ? "" : SourceWords(now.SubtitleLanguage);
		SubtitleModeSource = now is null ? "" : SourceWords(now.SubtitleMode);
		NextEpisodeSource = now is null ? "" : SourceWords(now.NextEpisode);
		AudioLanguageIsThisPc = now?.AudioLanguage == SiloSettingOrigin.ThisPc;
		SubtitleLanguageIsThisPc = now?.SubtitleLanguage == SiloSettingOrigin.ThisPc;
		SubtitleModeIsThisPc = now?.SubtitleMode == SiloSettingOrigin.ThisPc;
		NextEpisodeIsThisPc = now?.NextEpisode == SiloSettingOrigin.ThisPc;
		var here = now is null ? 0 : Origins(now).Count(x => x == SiloSettingOrigin.ThisPc);
		CanSaveToSiloProfile = here > 0;
		SiloProfileNote = now is null ? "" : note is { Length: > 0 } ? note : ProfileWords(here, now.Read || note is not null);
	}

	private static SiloSettingOrigin[] Origins(SiloResolvedSettings now) => [now.AudioLanguage, now.SubtitleLanguage, now.SubtitleMode, now.NextEpisode];

	private SiloProfileValues Picked => new(AudioLanguage?.Code ?? "", SubtitleLanguage?.Code ?? "", SubtitleMode?.Mode ?? UserConfiguration_SubtitleMode.Default, AutoPlayNextEpisode);

	// the page's picks kept for this PC, at once: no wait and nothing to lose (the client queues the write)
	private async Task SaveOnThisPc()
	{
		if (_siloNow is { } was)
		{
			await Keep(was, was.Changed(Picked), SiloProfileValues.None);
		}
	}

	// the page says it at once; false when it couldn't be written (the page says so), or it shows another profile by then
	private async Task<bool> Keep(SiloResolvedSettings was, SiloProfileValues picked, SiloProfileValues back)
	{
		if (_siloPage is not { } page)
		{
			return false;
		}

		if (picked == SiloProfileValues.None && back == SiloProfileValues.None)
		{
			SaveError = "";
			return true;
		}

		var writing = page.Silo.KeepOnThisPcAsync(page.Profile, picked, back);
		var now = page.Silo.ProfileKey == page.Profile ? page.Silo.KeptProfileSettings(was.Read) : null;
		if (now is not null)
		{
			ShowSiloSources(now);
		}

		var kept = await writing;
		if (kept && now is not null)
		{
			SubtitlesFollow(was, now);
		}

		if (_siloPage != page || page.Silo.ProfileKey != page.Profile)
		{
			return false;
		}

		if (!kept)
		{
			ShowSiloSources(page.Silo.KeptProfileSettings(was.Read) ?? was);
			SaveError = "Your change couldn't be saved on this PC. Check that its drive has free space, then try again.";
			return false;
		}

		if (_siloNow?.Changed(Picked) == SiloProfileValues.None)
		{
			SaveError = ""; // nothing the page shows is left unkept
		}

		return true;
	}

	// 1.12.3 play: Settings still means what it says: the subtitles kept on or off in the player go when what Settings says changed
	private void SubtitlesFollow(SiloResolvedSettings was, SiloResolvedSettings now)
	{
		if ((was.Values.SubtitleMode != now.Values.SubtitleMode || was.Values.SubtitleLanguage != now.Values.SubtitleLanguage)
			&& MpvIdentity.FromSession(settings) is { } identity && identity.UserId == _loadedUserId?.ToString("N"))
		{
			_ = KeptTrackChoices.ForgetSubtitlesAsync(mpvBackend, identity.ServerId, identity.UserId);
		}
	}

	/// <summary>"Use profile's" of one setting ("audio", "subtitles", "mode", "next"): this PC's choice of it goes, and the profile's shows.</summary>
	[RelayCommand]
	private async Task UseSiloProfile(string? setting)
	{
		if (_siloNow is not { } was || _loadedUserId is not { } user || SessionInfo.CurrentUser?.Id != user)
		{
			return;
		}

		var here = was.ThisPc;
		var back = setting switch
		{
			"audio" => new SiloProfileValues(AudioLanguage: here.AudioLanguage),
			"subtitles" => new SiloProfileValues(SubtitleLanguage: here.SubtitleLanguage),
			"mode" => new SiloProfileValues(SubtitleMode: here.SubtitleMode),
			"next" => new SiloProfileValues(NextEpisode: here.NextEpisode),
			_ => SiloProfileValues.None,
		};
		var writing = Keep(was, SiloProfileValues.None, back);
		var done = writing.IsCompleted;
		if (!done && _siloNow is { } now)
		{
			ShowSiloPreferences(user, now, null); // before the write is through, so a pick made meanwhile comes after it
		}

		// a write that failed: this PC's choice is still in force, and shows again with the words
		if ((await writing ? done : SaveError.Length > 0) && _siloNow is { } still && SessionInfo.CurrentUser?.Id == user)
		{
			var error = SaveError;
			ShowSiloPreferences(user, still, null);
			SaveError = error;
		}
	}

	/// <summary>Sends this PC's choices to the Silo profile, on the press only; what Silo doesn't take stays on this PC and is named.</summary>
	[RelayCommand(CanExecute = nameof(CanSaveToSiloProfile))]
	private async Task SaveToSiloProfile()
	{
		await _saving.WaitAsync();
		try
		{
			if (SiloProfile is not { } silo || _siloNow is not { } was || _loadedUserId is not { } user || SessionInfo.CurrentUser?.Id != user)
			{
				return;
			}

			CanSaveToSiloProfile = false;
			SiloProfileNote = "Saving to your Silo profile…";
			var saved = await silo.SaveProfileSettingsAsync(was.ThisPc);
			if (saved is null || SessionInfo.CurrentUser?.Id != user)
			{
				ShowSiloSources(_siloNow);
				return;
			}

			ShowSiloPreferences(user, saved.Now, SavedWords(saved));
			SubtitlesFollow(was, saved.Now);
		}
		catch (Exception)
		{
			if (_siloNow is { } still)
			{
				ShowSiloSources(still, "Your Silo profile couldn't be changed. Your choices are still on this PC. Try again.");
			}
		}
		finally
		{
			_saving.Release();
		}
	}

	/// <summary>What a save on the profile came to: all of it, or the settings Silo didn't take.</summary>
	public static string SavedWords(SiloSettingsSaved saved)
	{
		if (saved.All)
		{
			return "Saved to your Silo profile. Your other Silo apps follow it.";
		}

		if (saved.Refused == SiloProfileValues.None && !saved.Kept)
		{
			return "Saved to your Silo profile, but this PC couldn't note it, so its own choices still win here. Try again.";
		}

		var refused = saved.Refused == SiloProfileValues.None ? "" : $"Silo didn't save: {Names(saved.Refused)}. That stays on this PC. Try again.";
		var overruled = saved.Overruled is not { } own || own == SiloProfileValues.None ? ""
			: $"Saved to your Silo profile, but Silo uses another value on this device for: {Names(own)}. Your choice stays on this PC.";
		return $"{overruled} {refused}".Trim();
	}

	private static string Names(SiloProfileValues settings) => string.Join(", ", new[]
	{
		settings.AudioLanguage is null ? null : "preferred audio language",
		settings.SubtitleLanguage is null ? null : "preferred subtitle language",
		settings.SubtitleMode is null ? null : "subtitles",
		settings.NextEpisode is null ? null : "next episode countdown",
	}.OfType<string>());
}
