using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (the subtitle usability review): the player's subtitle keys. C turns on the track the profile would start with,
/// not the file's first; it goes back to what showed last in this title, whoever turned it off; and a forced track is never
/// what "on" means while the title has the whole dialogue.
/// </summary>
public sealed class PlayerSubtitleKeyTests
{
	private readonly List<(string Command, JsonObject? Args)> _sent = [];
	private readonly MpvControlsViewModel _vm;
	private string? _language = "eng";

	public PlayerSubtitleKeyTests()
	{
		_vm = new MpvControlsViewModel((command, args) =>
		{
			_sent.Add((command, args?.DeepClone() as JsonObject));
			return Task.CompletedTask;
		}, () => new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero))
		{
			PreferredSubtitleLanguage = () => _language,
		};
	}

	private static readonly BridgeTrack Japanese = new(1, "jpn", "Japanese - AAC - Stereo - Default", Codec: "aac", Channels: 2, IsDefault: true);
	private static readonly BridgeTrack EnglishAudio = new(2, "eng", "English - AAC - Stereo", Codec: "aac", Channels: 2);
	private static readonly BridgeTrack Arabic = new(3, "ara", "Arabic - SUBRIP", Codec: "subrip");
	private static readonly BridgeTrack Bulgarian = new(4, "bul", "Bulgarian - SUBRIP", Codec: "subrip");
	private static readonly BridgeTrack Czech = new(5, "cze", "Czech - SUBRIP", Codec: "subrip");
	private static readonly BridgeTrack English = new(6, "eng", "English - SUBRIP", Codec: "subrip");
	private static readonly BridgeTrack EnglishForced = new(7, "eng", "English - SUBRIP - Forced", Codec: "subrip", IsForced: true);
	private static readonly BridgeTrack Spanish = new(8, "spa", "Spanish - SUBRIP", Codec: "subrip");

	private void Tracks(IReadOnlyList<BridgeTrack> audio, IReadOnlyList<BridgeTrack> subtitles) =>
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Tracks, System.Text.Json.JsonSerializer.SerializeToNode(new BridgeTracks(audio, subtitles), Bridge.JsonOptions)));

	private void Playing(int? audio, int? subtitle) => _vm.OnState(new BridgeState { State = Bridge.States.Playing, AudioStreamIndex = audio, SubtitleStreamIndex = subtitle });

	private void C() => _ = _vm.Run(MpvControlsAction.ToggleSubtitles);

	private int[] Picks => [.. _sent.Where(x => x.Command == "set_subtitle").Select(x => (int)x.Args!["index"]!)];

	[Fact]
	public void C_TurnsOnTheProfilesLanguage_NotTheFilesFirstTrack()
	{
		Tracks([Japanese], [Arabic, Bulgarian, Czech, English]);
		Playing(audio: 1, subtitle: -1);

		C();

		Assert.Equal([English.Index], Picks);
		Assert.True(_vm.SubtitleChoices.Single(x => x.Index == English.Index).IsSelected, "the menu shows the track C turned on");
	}

	[Fact]
	public void C_WithNoLanguageChosen_TurnsOnTheAudiosLanguage_ThenTheFirstWholeTrack()
	{
		_language = "";
		Tracks([Japanese, EnglishAudio], [Arabic, EnglishForced, English]);
		Playing(audio: 2, subtitle: -1);
		C();
		Assert.Equal([English.Index], Picks);

		_sent.Clear();
		_language = null; // no session: the same as none chosen
		_vm.OnItem(new BridgeItem("another", "Another", "Movie"));
		Tracks([Japanese], [EnglishForced, Arabic, Bulgarian]);
		Playing(audio: 1, subtitle: -1);
		C();
		Assert.Equal([Arabic.Index], Picks);
	}

	[Fact]
	public void C_NeverPicksTheForcedTrack_WhileTheLanguageHasAWholeOne()
	{
		var signs = new BridgeTrack(9, "eng", "English - ASS - Default", StreamTitle: "Signs & Songs", Codec: "ass", IsDefault: true);
		Tracks([Japanese], [EnglishForced, signs, English]);
		Playing(audio: 1, subtitle: -1);

		C();

		Assert.Equal([English.Index], Picks);
	}

	[Fact]
	public void C_PicksPictureSubtitles_AsAnyOther()
	{
		var pictures = new BridgeTrack(9, "eng", "English - PGSSUB", Codec: "pgssub");
		Tracks([Japanese], [Spanish, pictures]);
		Playing(audio: 1, subtitle: -1);

		C();

		Assert.Equal([pictures.Index], Picks);
	}

	// the review of 1.22 (Minor 1): a default PGS track and a text track of the same language. On Silo the PGS one is burnt in
	// (a restart), so the key takes the text; the codec names are the server's and mpv's
	[Theory]
	[InlineData("pgssub")]
	[InlineData("PGSSUB")]
	[InlineData("hdmv_pgs_subtitle")]
	[InlineData("dvd_subtitle")]
	public void C_TakesTheTextTrack_OverPicturesOfTheSameLanguage(string codec)
	{
		var pictures = new BridgeTrack(9, "eng", "English - PGSSUB - Default", Codec: codec, IsDefault: true);
		Tracks([Japanese], [Spanish, pictures, English]);
		Playing(audio: 1, subtitle: -1);

		C();

		Assert.Equal([English.Index], Picks);
	}

	[Fact]
	public void C_GoesBackToPictures_WhenTheViewerPickedThem()
	{
		var pictures = new BridgeTrack(9, "eng", "English - PGSSUB", Codec: "pgssub");
		Tracks([Japanese], [pictures, English]);
		Playing(audio: 1, subtitle: pictures.Index);

		C();
		C();

		Assert.Equal([-1, pictures.Index], Picks);
	}

	[Fact]
	public void C_Off_ThenOn_GoesBackToWhatShowed()
	{
		Tracks([Japanese], [Arabic, English, Spanish]);
		Playing(audio: 1, subtitle: Spanish.Index); // the start's own pick, not the profile's language

		C();
		C();

		Assert.Equal([-1, Spanish.Index], Picks);
	}

	[Fact]
	public void C_GoesBackToTheMenusPick_InEitherOrder()
	{
		Tracks([Japanese], [Arabic, English, Spanish]);
		Playing(audio: 1, subtitle: -1);

		// the menu first: a pick, the menu's Off, then the key
		_ = _vm.SetSubtitle(Spanish.Index);
		_ = _vm.SetSubtitle(-1);
		C();
		Assert.Equal([Spanish.Index, -1, Spanish.Index], Picks);

		// the key first: off, on (Spanish again), the menu picks Arabic, then the key twice
		_sent.Clear();
		C();
		C();
		_ = _vm.SetSubtitle(Arabic.Index);
		C();
		C();
		Assert.Equal([-1, Spanish.Index, Arabic.Index, -1, Arabic.Index], Picks);
	}

	[Fact]
	public void C_InAnotherTitle_ForgetsTheLastOnesTrackNumber()
	{
		Tracks([Japanese], [Arabic, English, Spanish]);
		Playing(audio: 1, subtitle: Arabic.Index);
		C(); // off; Arabic (3) is what showed

		_vm.OnItem(new BridgeItem("another", "Another", "Movie"));
		Tracks([Japanese], [new BridgeTrack(3, "spa", "Spanish - SUBRIP"), new BridgeTrack(4, "eng", "English - SUBRIP")]);
		Playing(audio: 1, subtitle: -1);
		_sent.Clear();
		C();

		Assert.Equal([4], Picks); // English, not track 3 again (Spanish here)
	}

	[Fact]
	public void C_WhenTheTrackThatShowedIsGone_UsesTheRule()
	{
		Tracks([Japanese], [Arabic, English, Spanish]);
		Playing(audio: 1, subtitle: Spanish.Index);
		C();

		// the same title again with fewer tracks (another version of it, a restart on another source)
		Tracks([Japanese], [Arabic, English]);
		Playing(audio: 1, subtitle: -1);
		_sent.Clear();
		C();

		Assert.Equal([English.Index], Picks);
	}

	[Fact]
	public void C_TheSameTitleAgain_KeepsWhatShowed()
	{
		_vm.OnItem(new BridgeItem("one", "One", "Movie"));
		Tracks([Japanese], [Arabic, English, Spanish]);
		Playing(audio: 1, subtitle: Spanish.Index);
		C();

		_vm.OnItem(new BridgeItem("one", "One", "Movie")); // a restart for a track or quality change
		Tracks([Japanese], [Arabic, English, Spanish]);
		Playing(audio: 1, subtitle: -1);
		_sent.Clear();
		C();

		Assert.Equal([Spanish.Index], Picks);
	}

	[Fact]
	public void C_WhileAForcedTrackShows_TurnsOnTheWholeDialogue_AndNeverTurnsTheForcedLinesOffFirst()
	{
		// the review's finding 26: the profile has subtitles off, the film starts with its forced track; C used to send -1,
		// which the backend keeps as "off, forced too" for the profile's later titles
		Tracks([EnglishAudio], [Spanish, EnglishForced, English]);
		Playing(audio: 2, subtitle: EnglishForced.Index);

		C();
		Assert.Equal([English.Index], Picks);

		C();
		C();
		Assert.Equal([English.Index, -1, English.Index], Picks); // off is from the whole track; on is it again, never the forced one
	}

	[Fact]
	public void C_WhileAForcedTrackShows_AndNothingElseDoes_TurnsItOff()
	{
		Tracks([EnglishAudio], [EnglishForced]);
		Playing(audio: 2, subtitle: EnglishForced.Index);

		C();
		C();

		Assert.Equal([-1, EnglishForced.Index], Picks);
	}

	// the review of 1.22 (Major): English forced lines and a whole Spanish track. C turned Spanish on, from on and from off
	[Theory]
	[InlineData("eng")]
	[InlineData("")]
	[InlineData(null)]
	public void C_WhileAForcedTrackShows_NeverTurnsOnAnotherLanguage_ItTurnsThemOff(string? language)
	{
		_language = language;
		Tracks([EnglishAudio], [EnglishForced, Spanish]);
		Playing(audio: 2, subtitle: EnglishForced.Index);

		C();
		Assert.Equal([-1], Picks);
		Assert.Equal(MpvControlsViewModel.SubtitlesOffForcedNotice, _vm.ToastText);

		C();
		Assert.Equal([-1, EnglishForced.Index], Picks); // back to what showed, not Spanish
	}

	[Theory]
	[InlineData("eng")]
	[InlineData("")]
	public void C_FromOff_WithOnlyForcedLinesInTheLanguage_ShowsThem_NotAnotherLanguage(string language)
	{
		_language = language;
		Tracks([EnglishAudio], [EnglishForced, Spanish]);
		Playing(audio: 2, subtitle: -1);

		C();

		Assert.Equal([EnglishForced.Index], Picks);
		Assert.Equal(MpvControlsViewModel.SubtitlesNotice("English (Forced)"), _vm.ToastText);
	}

	[Fact]
	public void C_WhileAForcedTrackShows_DoesNotGoBackToAnotherLanguagesTrack_ThatShowedBefore()
	{
		Tracks([EnglishAudio], [EnglishForced, Spanish, English]);
		Playing(audio: 2, subtitle: -1);
		_ = _vm.SetSubtitle(Spanish.Index); // the menu, earlier in this title
		_ = _vm.SetSubtitle(EnglishForced.Index);
		_sent.Clear();

		C();

		Assert.Equal([English.Index], Picks);
	}

	[Fact]
	public void C_AfterTheMenuTurnedAForcedTrackOff_TurnsOnTheWholeDialogue()
	{
		Tracks([EnglishAudio], [EnglishForced, English]);
		Playing(audio: 2, subtitle: EnglishForced.Index);

		_ = _vm.SetSubtitle(-1); // the menu's Off: the viewer's own choice
		C();

		Assert.Equal([-1, English.Index], Picks);
	}

	[Fact]
	public void C_WithNoSubtitles_SendsNothing()
	{
		Tracks([Japanese], []);
		Playing(audio: 1, subtitle: null);

		C();

		Assert.Empty(_sent);
	}

	[Fact]
	public void TheLanguage_IsReadAtThePress_SoAChangeInSettingsCounts()
	{
		Tracks([Japanese], [Arabic, English, Spanish]);
		Playing(audio: 1, subtitle: -1);
		_language = "spa";

		C();

		Assert.Equal([Spanish.Index], Picks);
	}
}
