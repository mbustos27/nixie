using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Settings;

public interface ISettings
{
	ObservableCollection<SavedServer> Servers { get; }

	/// <summary>1.16.1: a server removed from this PC forgets the sorts and filters kept for it (<see cref="ViewModels.KeptChoices.ForgetServer"/>).</summary>
	void ForgetKeptChoices(SavedServer server);
	MediaPlayerType MediaPlayer { get; set; }

	/// <summary>Command that starts the mpv backend, see <see cref="SettingKeys.MpvBackendCommand"/>. Empty = automatic.</summary>
	string MpvBackendCommand { get; set; }

	/// <summary>fluentfin-mpv: who draws the controls over the mpv player's video, see <see cref="SettingKeys.MpvPlayerControls"/>.</summary>
	MpvPlayerControls MpvPlayerControls { get; set; }

	/// <summary>fluentfin-mpv: see <see cref="SettingKeys.ShowSkipPrompt"/>.</summary>
	bool ShowSkipPrompt { get; set; }

	/// <summary>Nixie 1.15 (bar): see <see cref="SettingKeys.MakeFramePreviews"/>.</summary>
	bool MakeFramePreviews { get; set; }

	/// <summary>fluentfin-mpv: see <see cref="SettingKeys.LookUpIntrosOnline"/>.</summary>
	bool LookUpIntrosOnline { get; set; }

	/// <summary>Nixie 1.19: see <see cref="SettingKeys.OpenRouterPort"/>.</summary>
	bool OpenRouterPort { get; set; }

	/// <summary>Nixie 1.15: see <see cref="SettingKeys.AskStillWatching"/>.</summary>
	bool AskStillWatching { get; set; }

	/// <summary>fluentfin-mpv: see <see cref="SettingKeys.LearnIntros"/>.</summary>
	bool LearnIntros { get; set; }

	// 1.6 skip
	/// <summary>1.6 skip: see <see cref="SettingKeys.AdsAndPreviewsAction"/>.</summary>
	string AdsAndPreviewsAction { get; set; }

	/// <summary>1.6 skip: see <see cref="SettingKeys.SkipRuleAction"/>.</summary>
	string SkipRuleAction { get; set; }
	// end 1.6 skip

	/// <summary>fluentfin-mpv: see <see cref="SettingKeys.MouseWheelVolume"/>.</summary>
	bool MouseWheelVolume { get; set; }

	/// <summary>fluentfin-mpv: see <see cref="SettingKeys.VolumeStep"/> (1 to 20).</summary>
	int VolumeStep { get; set; }

	/// <summary>Nixie 1.13 habits: what Nixie's player controls do by themselves (the record of the same name), each on by default.</summary>
	PlayerHabits PlayerHabits { get; set; }

	/// <summary>fluentfin-mpv: see <see cref="SettingKeys.SubtitleSize"/> (50 to 200, steps of 10).</summary>
	int SubtitleSize { get; set; }

	/// <summary>Seaglass: see <see cref="SettingKeys.Glass"/>.</summary>
	GlassChoice Glass { get; set; }

	/// <summary>Seaglass: see <see cref="SettingKeys.CheckForUpdates"/>.</summary>
	bool CheckForUpdates { get; set; }

	/// <summary>Seaglass: see <see cref="SettingKeys.UpdateState"/>.</summary>
	string UpdateState { get; set; }

	// 1.5 fixes
	/// <summary>1.5: see <see cref="SettingKeys.LeaveOutRewatching"/>.</summary>
	bool LeaveOutRewatching { get; set; }

	/// <summary>1.5: see <see cref="SettingKeys.HomeLetterKeysOff"/>.</summary>
	bool HomeLetterKeysOff { get; set; }
	// END 1.5 fixes

	/// <summary>1.13 (D1): see <see cref="SettingKeys.HomeNewInEachLibrary"/>.</summary>
	bool HomeNewInEachLibrary { get; set; }

	/// <summary>devlogs: see <see cref="SettingKeys.DetailedLogs"/>.</summary>
	bool DetailedLogs { get; set; }

	/// <summary>Nixie 1.17 (memory limiter): see <see cref="SettingKeys.MemoryLimit"/>.</summary>
	string MemoryLimit { get; set; }

	/// <summary>Nixie 1.17 (memory limiter): see <see cref="SettingKeys.PlayerCache"/>.</summary>
	string PlayerCache { get; set; }

	// 1.6 player
	/// <summary>1.6: see <see cref="SettingKeys.QualityAtHome"/>.</summary>
	Mpv.QualityChoice QualityAtHome { get; set; }

	/// <summary>1.6: see <see cref="SettingKeys.QualityAway"/>.</summary>
	Mpv.QualityChoice QualityAway { get; set; }

	/// <summary>1.6: see <see cref="SettingKeys.ShowPlaybackStatsButton"/>.</summary>
	bool ShowPlaybackStatsButton { get; set; }
	// end 1.6 player

	void ListenToChanges();

	void SaveServerDetails();
}

public partial class Settings(ILocalSettingsService localSettingsService, MediaPlayerAvailability? players = null) : ObservableObject, ISettings
{
	private bool _isListening;

	public ObservableCollection<SavedServer> Servers { get; set; } = localSettingsService.ReadSetting(SettingKeys.Servers);

	public MediaPlayerType MediaPlayer
	{
		// fluentfin-mpv (release 1.0): a saved player this copy cannot run (VLC, Flyleaf in the release) plays with MPV
		get => (players ?? MediaPlayerAvailability.ForThisApp).OrFallback(localSettingsService.ReadSetting(SettingKeys.MediaPlayerType));
		set => localSettingsService.SaveSetting(SettingKeys.MediaPlayerType, value);
	}

	public string MpvBackendCommand
	{
		get => localSettingsService.ReadSetting(SettingKeys.MpvBackendCommand) ?? "";
		set => localSettingsService.SaveSetting(SettingKeys.MpvBackendCommand, value ?? "");
	}

	public MpvPlayerControls MpvPlayerControls
	{
		get => localSettingsService.ReadSetting(SettingKeys.MpvPlayerControls);
		set => localSettingsService.SaveSetting(SettingKeys.MpvPlayerControls, value);
	}

	public GlassChoice Glass
	{
		// a stored value that is no longer a choice (a hand-edited file) reads as Automatic
		get => Enum.IsDefined(localSettingsService.ReadSetting(SettingKeys.Glass)) ? localSettingsService.ReadSetting(SettingKeys.Glass) : GlassChoice.Automatic;
		set => localSettingsService.SaveSetting(SettingKeys.Glass, value);
	}

	public bool CheckForUpdates
	{
		get
		{
			// Nixie 1.3.1: on by default, also where an older version wrote its old default (off) out (UpdateDefaults)
			Updates.UpdateDefaults.Apply(localSettingsService);
			return localSettingsService.ReadSetting(SettingKeys.CheckForUpdates);
		}
		set => localSettingsService.SaveSetting(SettingKeys.CheckForUpdates, value);
	}

	public string UpdateState
	{
		get => localSettingsService.ReadSetting(SettingKeys.UpdateState) ?? "";
		set => localSettingsService.SaveSetting(SettingKeys.UpdateState, value ?? "");
	}

	// 1.5 fixes
	public bool LeaveOutRewatching
	{
		get => localSettingsService.ReadSetting(SettingKeys.LeaveOutRewatching);
		set => localSettingsService.SaveSetting(SettingKeys.LeaveOutRewatching, value);
	}

	public bool HomeLetterKeysOff
	{
		get => localSettingsService.ReadSetting(SettingKeys.HomeLetterKeysOff);
		set => localSettingsService.SaveSetting(SettingKeys.HomeLetterKeysOff, value);
	}
	// END 1.5 fixes

	// 1.13 (D1)
	public bool HomeNewInEachLibrary
	{
		get => localSettingsService.ReadSetting(SettingKeys.HomeNewInEachLibrary);
		set => localSettingsService.SaveSetting(SettingKeys.HomeNewInEachLibrary, value);
	}

	public bool DetailedLogs
	{
		get => localSettingsService.ReadSetting(SettingKeys.DetailedLogs);
		set => localSettingsService.SaveSetting(SettingKeys.DetailedLogs, value);
	}

	// 1.6 player
	public Mpv.QualityChoice QualityAtHome
	{
		get => Mpv.QualityChoice.FromSetting(localSettingsService.ReadSetting(SettingKeys.QualityAtHome));
		set => localSettingsService.SaveSetting(SettingKeys.QualityAtHome, (value ?? Mpv.QualityChoice.Auto).ToSetting());
	}

	public Mpv.QualityChoice QualityAway
	{
		get => Mpv.QualityChoice.FromSetting(localSettingsService.ReadSetting(SettingKeys.QualityAway));
		set => localSettingsService.SaveSetting(SettingKeys.QualityAway, (value ?? Mpv.QualityChoice.Auto).ToSetting());
	}

	public string MemoryLimit
	{
		get => localSettingsService.ReadSetting(SettingKeys.MemoryLimit) ?? MemoryBudget.Auto;
		set => localSettingsService.SaveSetting(SettingKeys.MemoryLimit, value);
	}

	public string PlayerCache
	{
		get => localSettingsService.ReadSetting(SettingKeys.PlayerCache) ?? MemoryBudget.CacheStandard;
		set => localSettingsService.SaveSetting(SettingKeys.PlayerCache, value);
	}

	public bool ShowPlaybackStatsButton
	{
		get => localSettingsService.ReadSetting(SettingKeys.ShowPlaybackStatsButton);
		set => localSettingsService.SaveSetting(SettingKeys.ShowPlaybackStatsButton, value);
	}
	// end 1.6 player

	public bool ShowSkipPrompt
	{
		get => localSettingsService.ReadSetting(SettingKeys.ShowSkipPrompt);
		set => localSettingsService.SaveSetting(SettingKeys.ShowSkipPrompt, value);
	}

	public bool MakeFramePreviews
	{
		get => localSettingsService.ReadSetting(SettingKeys.MakeFramePreviews);
		set => localSettingsService.SaveSetting(SettingKeys.MakeFramePreviews, value);
	}

	public bool AskStillWatching
	{
		get => localSettingsService.ReadSetting(SettingKeys.AskStillWatching);
		set => localSettingsService.SaveSetting(SettingKeys.AskStillWatching, value);
	}

	public bool LookUpIntrosOnline
	{
		get => localSettingsService.ReadSetting(SettingKeys.LookUpIntrosOnline);
		set => localSettingsService.SaveSetting(SettingKeys.LookUpIntrosOnline, value);
	}

	public bool OpenRouterPort
	{
		get => localSettingsService.ReadSetting(SettingKeys.OpenRouterPort);
		set => localSettingsService.SaveSetting(SettingKeys.OpenRouterPort, value);
	}

	public bool LearnIntros
	{
		get => localSettingsService.ReadSetting(SettingKeys.LearnIntros);
		set => localSettingsService.SaveSetting(SettingKeys.LearnIntros, value);
	}

	// 1.6 skip
	public string AdsAndPreviewsAction
	{
		get => localSettingsService.ReadSetting(SettingKeys.AdsAndPreviewsAction);
		set => localSettingsService.SaveSetting(SettingKeys.AdsAndPreviewsAction, value);
	}

	public string SkipRuleAction
	{
		get => localSettingsService.ReadSetting(SettingKeys.SkipRuleAction);
		set => localSettingsService.SaveSetting(SettingKeys.SkipRuleAction, value);
	}
	// end 1.6 skip

	public bool MouseWheelVolume
	{
		get => localSettingsService.ReadSetting(SettingKeys.MouseWheelVolume);
		set => localSettingsService.SaveSetting(SettingKeys.MouseWheelVolume, value);
	}

	public int VolumeStep
	{
		get => Math.Clamp(localSettingsService.ReadSetting(SettingKeys.VolumeStep), 1, 20);
		set => localSettingsService.SaveSetting(SettingKeys.VolumeStep, Math.Clamp(value, 1, 20));
	}

	// Nixie 1.13 habits
	public PlayerHabits PlayerHabits
	{
		get => PlayerHabits.Read(localSettingsService);
		set => PlayerHabits.Save(localSettingsService, value ?? PlayerHabits.Default);
	}

	public int SubtitleSize
	{
		get => Mpv.SubtitleSizes.Clamp(localSettingsService.ReadSetting(SettingKeys.SubtitleSize));
		set => localSettingsService.SaveSetting(SettingKeys.SubtitleSize, Mpv.SubtitleSizes.Clamp(value));
	}

	public void ForgetKeptChoices(SavedServer server) => ViewModels.KeptChoices.ForgetServer(localSettingsService, server.PublicUrl, server.LocalUrl, server.SiloUrl);

	public void SaveServerDetails() => localSettingsService.SaveSetting(SettingKeys.Servers, Servers);

	public void ListenToChanges()
	{
		if (_isListening)
		{
			return;
		}

		Servers.CollectionChanged += Servers_CollectionChanged;
		foreach (var server in Servers)
		{
			server.Users.CollectionChanged += Users_CollectionChanged;
		}


		_isListening = true;
	}

	private void Servers_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
	{
		if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add)
		{
			foreach (SavedServer newServer in e.NewItems?.OfType<SavedServer>() ?? [])
			{
				newServer.Users.CollectionChanged += Users_CollectionChanged;
			}
		}

		else if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove)
		{
			foreach (SavedServer oldServer in e.OldItems?.OfType<SavedServer>() ?? [])
			{
				oldServer.Users.CollectionChanged -= Users_CollectionChanged;
			}
		}

		localSettingsService.SaveSetting(SettingKeys.Servers, Servers);
	}

	private void Users_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
	{
		localSettingsService.SaveSetting(SettingKeys.Servers, Servers);
	}
}

