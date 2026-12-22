using System.Text.Json.Nodes;
using System.Xml.Linq;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (the subtitle usability review, finding 4): the bar shows whether subtitles are on. The view model's state
/// follows every way they change (a key, the menu, the backend's own choice, another title), and the Audio and subtitles
/// button draws it (filled or outline), says it in its tooltip and gives it to a screen reader as a toggle's state.
/// </summary>
public sealed class PlayerSubtitlesOnOffTests
{
	private readonly List<(string Command, JsonObject? Args)> _sent = [];
	private readonly MpvControlsViewModel _vm;
	private readonly List<string?> _changed = [];

	public PlayerSubtitlesOnOffTests()
	{
		_vm = new MpvControlsViewModel((command, args) =>
		{
			_sent.Add((command, args?.DeepClone() as JsonObject));
			return Task.CompletedTask;
		}, () => new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero))
		{
			PreferredSubtitleLanguage = () => "eng",
		};
		_vm.PropertyChanged += (_, e) => _changed.Add(e.PropertyName);
	}

	private static readonly BridgeTrack Audio = new(1, "eng", "English - AAC - Stereo", Codec: "aac", Channels: 2, IsDefault: true);
	private static readonly BridgeTrack Spanish = new(3, "spa", "Spanish - SUBRIP", Codec: "subrip");
	private static readonly BridgeTrack English = new(4, "eng", "English - SUBRIP", Codec: "subrip");
	private static readonly BridgeTrack EnglishCaptions = new(5, "eng", "English - SUBRIP - SDH", Codec: "subrip", IsHearingImpaired: true);

	private void Tracks(IReadOnlyList<BridgeTrack> audio, IReadOnlyList<BridgeTrack> subtitles) =>
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Tracks, System.Text.Json.JsonSerializer.SerializeToNode(new BridgeTracks(audio, subtitles), Bridge.JsonOptions)));

	private void Playing(int? audio, int? subtitle) => _vm.OnState(new BridgeState { State = Bridge.States.Playing, AudioStreamIndex = audio, SubtitleStreamIndex = subtitle });

	private (bool On, string State) Shown => (_vm.SubtitlesOn, _vm.SubtitlesState);

	[Fact]
	public void TheState_FollowsEveryWayTheSubtitlesChange()
	{
		Assert.Equal((false, ""), Shown); // nothing known yet

		Tracks([Audio], [Spanish, English, EnglishCaptions]);
		Playing(audio: 1, subtitle: -1);
		Assert.Equal((false, "Subtitles: off"), Shown);

		_ = _vm.Run(MpvControlsAction.ToggleSubtitles); // the key
		Assert.Equal((true, "Subtitles: English"), Shown);

		_ = _vm.SetSubtitle(EnglishCaptions.Index); // the menu
		Assert.Equal((true, "Subtitles: English (CC)"), Shown);

		Playing(audio: 1, subtitle: Spanish.Index); // the backend's own choice (a restart, a kept choice)
		Assert.Equal((true, "Subtitles: Spanish"), Shown);

		_ = _vm.SetSubtitle(-1); // the menu's Off
		Assert.Equal((false, "Subtitles: off"), Shown);

		_ = _vm.Run(MpvControlsAction.CycleSubtitles); // V
		Assert.Equal((true, "Subtitles: Spanish"), Shown);

		_vm.OnItem(new BridgeItem("next", "Next", "Episode")); // another title: nothing known until its tracks come
		Assert.Equal((false, ""), Shown);
	}

	[Fact]
	public void ATitleWithNoSubtitles_IsNeitherOnNorOff()
	{
		Tracks([Audio], []);
		Playing(audio: 1, subtitle: null);

		Assert.Equal((false, ""), Shown);
	}

	[Fact]
	public void TheViewHears_EachChange()
	{
		Tracks([Audio], [English]);
		Playing(audio: 1, subtitle: -1);

		_changed.Clear();
		_ = _vm.Run(MpvControlsAction.ToggleSubtitles);
		Assert.Contains(nameof(MpvControlsViewModel.SubtitlesOn), _changed);
		Assert.Contains(nameof(MpvControlsViewModel.SubtitlesState), _changed);

		_changed.Clear();
		Playing(audio: 1, subtitle: -1); // the backend turned them off
		Assert.Contains(nameof(MpvControlsViewModel.SubtitlesOn), _changed);
	}

	// -- the button, read from the markup and its class (the app is not started here) ----------------------------------

	private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
	private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

	private static string FindUp(params string[] parts)
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			var candidate = Path.Combine([dir.FullName, .. parts]);
			if (File.Exists(candidate))
			{
				return candidate;
			}
		}

		throw new FileNotFoundException(Path.Combine(parts));
	}

	private static XElement TracksButton() =>
		XDocument.Load(FindUp("ui", "FluentFin", "Controls", "MpvPlayerControls.xaml")).Descendants().Single(e => (string?)e.Attribute(X + "Name") == "TracksButton");

	[Fact]
	public void TheButton_IsFilledWhenOn_AndAnOutlineWhenOff()
	{
		var button = TracksButton();
		Assert.Equal("SubtitleStateButton", button.Name.LocalName);
		Assert.Equal("{x:Bind Controls.SubtitlesOn, Mode=OneWay}", (string?)button.Attribute("IsOn"));

		// exactly one of the two shows: the font's outline while off, the drawn filled one while on, at the same size
		var outline = button.Descendants(Presentation + "FontIcon").Single();
		Assert.Equal("\uE8BD", (string?)outline.Attribute("Glyph"));
		Assert.Equal("{x:Bind CollapsedIf(Controls.SubtitlesOn), Mode=OneWay}", (string?)outline.Attribute("Visibility"));
		var filled = button.Descendants(Presentation + "PathIcon").Single().Parent!;
		Assert.Equal("{x:Bind VisibleIf(Controls.SubtitlesOn), Mode=OneWay}", (string?)filled.Attribute("Visibility"));
		Assert.Equal((string?)outline.Attribute("FontSize"), (string?)filled.Attribute("Width"));
		Assert.Equal((string?)outline.Attribute("FontSize"), (string?)filled.Attribute("Height"));

		// no brush of its own on either: each takes the button's, so every theme's colors and hover states hold
		Assert.Null(outline.Attribute("Foreground"));
		Assert.Null(button.Descendants(Presentation + "PathIcon").Single().Attribute("Foreground"));
	}

	[Fact]
	public void TheButton_SaysTheStateInItsTooltip_AndKeepsItsName()
	{
		var button = TracksButton();
		Assert.Equal("Audio and subtitles", (string?)button.Attribute(XName.Get("AutomationProperties.Name")));
		Assert.Equal("{x:Bind TracksToolTip(Controls.HasTrackChoice, Controls.SubtitlesState), Mode=OneWay}", (string?)button.Attribute(XName.Get("ToolTipService.ToolTip")));

		var code = File.ReadAllText(FindUp("ui", "FluentFin", "Controls", "MpvPlayerControls.xaml.cs"));
		Assert.Contains("$\"Audio and subtitles\\n{subtitles}\"", code);
		Assert.Contains("\"No other audio or subtitles\"", code);
	}

	[Fact]
	public void TheButton_GivesAScreenReaderTheState_AsAToggles()
	{
		var code = File.ReadAllText(FindUp("ui", "FluentFin", "Controls", "SubtitleStateButton.cs"));
		Assert.Contains("ButtonAutomationPeer(owner), IToggleProvider", code); // still a button (it opens the panel), with a state
		Assert.Contains("patternInterface == PatternInterface.Toggle ? this", code);
		Assert.Contains("RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty", code); // said as it changes, not only when asked
		Assert.Equal("OnSubtitlesToggleRequested", (string?)TracksButton().Attribute("ToggleRequested"));
	}

	[Fact]
	public void EveryTheme_UsesThisOneButton()
	{
		// Drive-in, Editorial, Classic and Cinematic share the player's controls: none draws an Audio and subtitles button of its own
		var themes = new DirectoryInfo(Path.GetDirectoryName(FindUp("ui", "FluentFin", "Controls", "MpvPlayerControls.xaml"))!).Parent!.GetDirectories("Themes").Single();
		var own = themes.EnumerateFiles("*.xaml", SearchOption.AllDirectories).Where(f => File.ReadAllText(f.FullName).Contains("x:Name=\"TracksButton\"", StringComparison.Ordinal)).Select(f => f.Name);
		Assert.Empty(own);
	}
}
