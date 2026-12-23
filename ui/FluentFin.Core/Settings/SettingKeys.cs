using System.Collections.ObjectModel;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Settings;

public static class SettingKeys
{
	public static Key<ObservableCollection<SavedServer>> Servers { get; } = new Key<ObservableCollection<SavedServer>>("Servers", []);
	// the default applies to new installs only: ReadSetting stores the value it returns, so an install that has a stored choice keeps it
	public static Key<MediaPlayerType> MediaPlayerType { get; } = new Key<MediaPlayerType>("MediaPlayerType", Contracts.Services.MediaPlayerType.Mpv);

	/// <summary>
	/// Optional override of the command that starts the mpv backend, everything before <c>--config-dir</c>
	/// (for example <c>C:\shim\.venv\Scripts\python.exe -I -m jellyfin_mpv_shim.bridge</c>). Empty = find it automatically.
	/// </summary>
	public static Key<string> MpvBackendCommand { get; } = new Key<string>("MpvBackendCommand", "");

	// fluentfin-mpv: Settings > Playback, kept on this PC (docs/research/ux-review.md T1). FluentFin's own players use them;
	// the MPV player does not yet: the bridge has no field for them (docs/BRIDGE.md v1). Except with FluentFin's player
	// controls over it (MpvPlayerControls below): those take the wheel and the volume step.

	/// <summary>Show the Skip intro / Skip credits button during those segments.</summary>
	public static Key<bool> ShowSkipPrompt { get; } = new Key<bool>("ShowSkipPrompt", true);

	/// <summary>
	/// Look intros up online when neither the server nor the file's chapters have them (TheIntroDB, and AniSkip for anime, with arm.haglund.dev mapping the show's ID to MyAnimeList). Off
	/// until the user turns it on: the show's public id, season, episode and length are sent, nothing else.
	/// </summary>
	public static Key<bool> LookUpIntrosOnline { get; } = new Key<bool>("LookUpIntrosOnline", false);

	// Nixie 1.19 (social, extras): three opt-in sites, each off until the person turns it on (Core\Outside\Extras.cs)
	public static Key<bool> ExtraTvMaze { get; } = new Key<bool>("ExtraTvMaze", false);
	public static Key<bool> ExtraAniList { get; } = new Key<bool>("ExtraAniList", false);
	public static Key<bool> ExtraMdbList { get; } = new Key<bool>("ExtraMdbList", false);
	public static Key<string> MdbListList { get; } = new Key<string>("MdbListList", "");

	/// <summary>The MDBList key, kept encrypted for this Windows user (DPAPI), as the TMDb token is.</summary>
	public static Key<byte[]?> MdbListKey { get; } = new Key<byte[]?>("MdbListKey", (byte[]?)null);

	/// <summary>Nixie 1.19 (social, Watch together, Beta): ask the router to open the invite's port while a party is hosted. Off unless the person turns it on.</summary>
	public static Key<bool> OpenRouterPort { get; } = new Key<bool>("OpenRouterPort", false);

	/// <summary>Nixie 1.20 (hole punching): connect to a friend without a forwarded port, by asking a STUN server for this PC's public address. Off unless the person turns it on: a STUN server sees this PC's IP.</summary>
	public static Key<bool> DirectLink { get; } = new Key<bool>("DirectLink", false);

	/// <summary>1.20: the STUN servers Direct link asks, one per line ("host" or "host:port"). Pre-filled; the person can edit the list.</summary>
	public static Key<string> StunServers { get; } = new Key<string>("StunServers", FluentFin.Core.Social.Punch.StunServers.Default);

	/// <summary>Nixie 1.21 (friend inbox): friends' suggestions and watch invites arrive on their own, through the relay. Off unless the person turns it on: the relay sees keys, times and this PC's IP.</summary>
	public static Key<bool> FriendInbox { get; } = new Key<bool>("FriendInbox", false);

	/// <summary>1.21: the relay (tools/friend-inbox). No screen sets it: a test names its own on this PC.</summary>
	public static Key<string> FriendInboxRelay { get; } = new Key<string>("FriendInboxRelay", "https://nixie-friend-inbox.moisesbustos27.workers.dev");

	/// <summary>
	/// Nixie 1.23 (friend status): with the friend inbox on, friends' status is read from the relay and this PC's goes to the friends picked for it
	/// (nobody, until the person picks). Off: nothing of it is asked or written, and what the relay held is taken back.
	/// Off unless the person turns it on (More options on the Friends page): reading lets each friend's key into this PC's box on the relay,
	/// which the relay sees, so someone who had the inbox on before 1.23 sends nothing new by upgrading.
	/// </summary>
	public static Key<bool> FriendStatus { get; } = new Key<bool>("FriendStatus", false);

	/// <summary>
	/// 1.23 (one-click invites): a watch party may go through the relay's room when the two PCs can't reach each other directly. It only counts while the
	/// friend inbox is on (off, the relay is never contacted). No screen sets it yet: turned off, parties are direct or not at all, as in 1.22.
	/// </summary>
	public static Key<bool> WatchRelay { get; } = new Key<bool>("WatchRelay", true);

	/// <summary>Remember where the user skips the start of an episode and offer it on the season's later episodes.</summary>
	public static Key<bool> LearnIntros { get; } = new Key<bool>("LearnIntros", true);

	// 1.6 skip: Settings > Playback's skip rules (docs/BRIDGE.md §4 set_skip_options). "Learn skips from my seeks" is
	// LearnIntros above, renamed on screen only, so a 1.5 choice carries over.

	/// <summary>1.6 skip: the server's ad and preview segments: "off", "ask" (a Skip button, the default) or "always".</summary>
	public static Key<string> AdsAndPreviewsAction { get; } = new Key<string>("AdsAndPreviewsAction", "ask");

	/// <summary>1.6 skip: "When a show has a skip rule": "ask" (a Skip button, the default) or "always" (skip it by itself).</summary>
	public static Key<string> SkipRuleAction { get; } = new Key<string>("SkipRuleAction", "ask");
	// end 1.6 skip

	/// <summary>The mouse wheel over the video changes the volume.</summary>
	public static Key<bool> MouseWheelVolume { get; } = new Key<bool>("MouseWheelVolume", true);

	/// <summary>How much one wheel notch or arrow key changes the volume, in percent.</summary>
	public static Key<int> VolumeStep { get; } = new Key<int>("VolumeStep", 5);

	/// <summary>fluentfin-mpv: the subtitle text size in the mpv player's controls, in percent (50 to 200), kept on this PC.</summary>
	public static Key<int> SubtitleSize { get; } = new Key<int>("SubtitleSize", 100);

	/// <summary>
	/// Seaglass: Settings > Check for updates. Nixie 1.3.1: on by default (the user confirmed): Nixie asks GitHub for its latest
	/// release when it opens and once a day; nothing else is sent. A saved off from an older version is the old default unless
	/// the check ever ran (<see cref="Updates.UpdateDefaults"/>).
	/// </summary>
	public static Key<bool> CheckForUpdates { get; } = new Key<bool>("CheckForUpdates", true);

	/// <summary>Seaglass: what the update check remembers (when it last asked, the release it found, the one dismissed), as JSON: <see cref="Updates.UpdateState"/>.</summary>
	public static Key<string> UpdateState { get; } = new Key<string>("UpdateState", "");

	// 1.5 updater
	/// <summary>
	/// Nixie 1.5: Settings > Install when I close Nixie. Off by default (the owner's 1.5 choice): an update that is downloaded and
	/// checked installs only on "Restart to update"; with this on, also quietly as Nixie closes. Kept on this PC.
	/// </summary>
	public static Key<bool> InstallUpdatesOnClose { get; } = new Key<bool>("InstallUpdatesOnClose", false);
	// end 1.5 updater

	/// <summary>Seaglass: how much glass the app shows (Settings > Appearance), kept on this PC. Automatic by default.</summary>
	public static Key<GlassChoice> Glass { get; } = new Key<GlassChoice>("Glass", GlassChoice.Automatic);

	/// <summary>
	/// fluentfin-mpv: who draws the player controls with the mpv player (docs/research/player-controls.md). FluentFin's own
	/// by default (the user's choice, 2026-11-15); without a libmpv that does composition output next to FluentFin, the
	/// player falls back to mpv's controls and says so (MpvVideoSurfaceChoice).
	/// </summary>
	public static Key<MpvPlayerControls> MpvPlayerControls { get; } = new Key<MpvPlayerControls>("MpvPlayerControls", global::FluentFin.Core.Settings.MpvPlayerControls.FluentFin);

	// 1.5 fixes
	/// <summary>
	/// 1.5 (the owner's choice): Settings' "Include shows I'm rewatching" turned off. Up next and Continue Watching include
	/// shows being watched again (on since 1.4.1, sg-cw) unless this is true: then Next Up is asked without rewatching, and
	/// Continue Watching leaves out an episode that is watched and being watched again (Jellyfin 12 keeps it marked watched
	/// meanwhile). Kept on this PC: Jellyfin web keeps its own in the browser. Stored the other way round from the switch, so
	/// that a settings store that says nothing (a new install, a test's) keeps rewatching in.
	/// </summary>
	public static Key<bool> LeaveOutRewatching { get; } = new Key<bool>("UpNextLeaveOutRewatching", false);

	/// <summary>
	/// 1.5 (the button review's L1, L2; WCAG 2.1.4): Settings' "Letter keys on Home" turned off: N and C no longer take the
	/// keyboard to Up next and Continue watching. Stored the other way round from the switch (on by default).
	/// </summary>
	public static Key<bool> HomeLetterKeysOff { get; } = new Key<bool>("HomeLetterKeysOff", false);

	/// <summary>1.15 (setup seam, not wired yet): "Make previews when the server has none". The default is decided by the plan's P1.</summary>
	public static Key<bool> MakeFramePreviews { get; } = new Key<bool>("MakeFramePreviews", false);

	/// <summary>1.15 (setup seam, not wired yet): "Ask if I'm still watching" (on by default).</summary>
	public static Key<bool> AskStillWatching { get; } = new Key<bool>("AskStillWatching", true);
	// END 1.5 fixes

	/// <summary>
	/// 1.13 (D1): Settings' "A New in row for each library". Off by default: Home shows one "New films" and one "New shows" row, each
	/// of every film or show library's newest; on, Home shows a "New in &lt;library&gt;" row for each library as before 1.13. Kept on this PC.
	/// </summary>
	public static Key<bool> HomeNewInEachLibrary { get; } = new Key<bool>("HomeNewInEachLibrary", false);

	/// <summary>
	/// devlogs (2026-12-06): Settings &gt; About, "Detailed logs": a fuller log on this PC (Debug lines, where each came from, the
	/// player's own at DEBUG). Off by default; <c>NIXIE_LOG_LEVEL</c> overrides it (<see cref="NixieLogLevel.For"/>). Read at the
	/// start before the settings service exists (<see cref="NixieLogLevel.ReadSwitch"/>).
	/// </summary>
	public static Key<bool> DetailedLogs { get; } = new Key<bool>("DetailedLogs", false);

	/// <summary>
	/// Nixie 1.17 (memory limiter): Settings, "Memory limit": <see cref="MemoryBudget.Auto"/>, Low, Balanced, Generous or Off. The soft
	/// budget Nixie tidies up to, and the one its player's cache is scaled to (<c>set_memory_budget</c>, docs/BRIDGE.md §4). Kept on this PC.
	/// </summary>
	public static Key<string> MemoryLimit { get; } = new Key<string>("MemoryLimit", MemoryBudget.Auto);

	/// <summary>Nixie 1.17 (memory limiter): Settings, "Video buffer": <see cref="MemoryBudget.CacheStandard"/> (150 MB ahead) or Small (75 MB). Kept on this PC.</summary>
	public static Key<string> PlayerCache { get; } = new Key<string>("PlayerCache", MemoryBudget.CacheStandard);

	// 1.6 player
	/// <summary>
	/// 1.6: Settings &gt; Playback, the default quality when the server is at home (1.5's local-or-remote rule, the backend's):
	/// <see cref="Mpv.QualityChoice.ToSetting"/>'s "auto", "original" or a cap in bits per second. Auto by default, and Nixie
	/// never moves it by itself. Sent before every play (<c>set_quality_defaults</c>, docs/BRIDGE.md §4). Kept on this PC.
	/// </summary>
	public static Key<string> QualityAtHome { get; } = new Key<string>("QualityAtHome", "auto");

	/// <summary>1.6: the default quality when the server is away (remote), as <see cref="QualityAtHome"/>.</summary>
	public static Key<string> QualityAway { get; } = new Key<string>("QualityAway", "auto");

	/// <summary>1.6: Settings &gt; Playback, "Show the Playback stats button" in the player. Off by default; the I key works either way.</summary>
	public static Key<bool> ShowPlaybackStatsButton { get; } = new Key<bool>("ShowPlaybackStatsButton", false);
	// end 1.6 player

	// 1.7 keyless: Settings > Look up lists online (Core\Outside). One switch per outside source (1.13: the two keyless ones on by
	// default, the others off until the user turns them on): Nixie fetches public lists and matches them on this PC; nothing about
	// the server, account or library is sent.
	/// <summary>
	/// 1.7: franchise and keyword names from TMDb's daily export files. No key. Nixie 1.13 (clear): on by default
	/// (a public file, the same for everyone; an older install's saved off is turned on once, <see cref="Outside.OutsideDefaults"/>).
	/// </summary>
	public static Key<bool> LookUpTmdbExports { get; } = new Key<bool>("LookUpTmdbExports", true);

	/// <summary>1.7: awards and finer genres from Wikidata's query service. No key. Nixie 1.13 (clear): on by default, as TMDb's exports.</summary>
	public static Key<bool> LookUpWikidata { get; } = new Key<bool>("LookUpWikidata", true);

	/// <summary>1.7: trending, popular, anticipated and box office lists from Trakt (stream T's source). Off by default.</summary>
	public static Key<bool> LookUpTrakt { get; } = new Key<bool>("LookUpTrakt", false);

	/// <summary>1.7: trending lists from TMDb's API with the user's own token (stream T's source). Off by default.</summary>
	public static Key<bool> LookUpTmdbTrending { get; } = new Key<bool>("LookUpTmdbTrending", false);

	/// <summary>
	/// 1.7: Wikidata's query endpoint (<see cref="Outside.WikidataEndpoint"/>'s name): "Wikidata" (query.wikidata.org, the
	/// default), "Next" (query-next.wikidata.org), "QLever" or "Custom" (<see cref="WikidataCustomEndpoint"/>).
	/// </summary>
	public static Key<string> WikidataEndpoint { get; } = new Key<string>("WikidataEndpoint", "Wikidata");

	/// <summary>1.7: the custom Wikidata endpoint's address (https, no credentials); used only when <see cref="WikidataEndpoint"/> is "Custom".</summary>
	public static Key<string> WikidataCustomEndpoint { get; } = new Key<string>("WikidataCustomEndpoint", "");

	// 1.7 trending: stream T's keys (the TMDb token's) go here.
	/// <summary>
	/// 1.7: the user's own TMDb API Read Access Token for "TMDb trending", as Windows DPAPI-protected bytes (the current Windows
	/// user only); null when none. Read and written through <see cref="Outside.TmdbToken"/> only: never logged, never in an
	/// address.
	/// </summary>
	public static Key<byte[]?> TmdbReadAccessToken { get; } = new Key<byte[]?>("TmdbReadAccessToken", (byte[]?)null);
	// end 1.7 trending
	// end 1.7 keyless

	// 1.10 trailer (B11)
	/// <summary>
	/// 1.10: Settings &gt; Playback, "Look up trailers on TMDb": when the server lists no trailer for a film or show, the Trailer
	/// button asks TMDb for one by the title's TMDb id (<see cref="Outside.TmdbTrailerLookup"/>). Only on a press, never on a
	/// page draw. On by default: the press is the user's ask, as a YouTube trailer's is (the owner's decision of 2026-11-29).
	/// </summary>
	public static Key<bool> LookUpTmdbTrailers { get; } = new Key<bool>("LookUpTmdbTrailers", true);
	// end 1.10 trailer
}

/// <summary>fluentfin-mpv: who draws the controls over the mpv player's video.</summary>
public enum MpvPlayerControls
{
	/// <summary>mpv's own on-screen controller (the shim's OSC with FluentFin's look), mpv in a window of the backend's.</summary>
	Mpv,

	/// <summary>FluentFin's controls over an mpv inside FluentFin (libmpv, composition mode); the backend attaches to it.</summary>
	FluentFin,
}


/// <summary>Seaglass: Settings > Appearance > Glass. Automatic follows Windows (transparency, animation, high contrast).</summary>
public enum GlassChoice
{
	Automatic,
	Full,
	Reduced,
	Solid,
}
