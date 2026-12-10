using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (clear): the Skip pill says what it skips and for how long, "Skip intro (0:18)". Narrator keeps the plain name ("Skip intro",
/// which the gate and the X's "Hide Skip intro" use) and hears the length as words in its help text ("18 seconds").
/// </summary>
public sealed class ClearSkipPillTests
{
	private const string Item = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee1";
	private readonly MpvControlsViewModel _vm = new((_, _) => Task.CompletedTask, () => new DateTimeOffset(2026, 12, 9, 13, 0, 0, TimeSpan.Zero));

	private static long Ticks(double seconds) => TimeSpan.FromSeconds(seconds).Ticks;

	private void Playing(double durationSeconds = 600)
	{
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Item, JsonNode.Parse($$"""{"itemId": "{{Item}}", "name": "Pilot", "type": "Episode", "runTimeTicks": {{Ticks(durationSeconds)}}}""")));
		_vm.OnState(new BridgeState { State = Bridge.States.Playing, ItemId = Item, DurationTicks = Ticks(durationSeconds) });
		_vm.OnPosition(new BridgePosition(Ticks(5), Ticks(durationSeconds)));
	}

	private void Offer(string type, double start, double end, string source = "server") =>
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Segments, JsonNode.Parse($$"""
			{"itemId": "{{Item}}", "segments": [{"type": "{{type}}", "startTicks": {{Ticks(start)}}, "endTicks": {{Ticks(end)}}, "action": "ask", "source": "{{source}}"}], "current": 0}
			""")));

	[Fact]
	public void ThePill_SaysWhatItSkips_AndHowLong()
	{
		Playing();
		Offer("Intro", 2, 20);

		Assert.True(_vm.IsSkipVisible);
		Assert.Equal("Skip intro (0:18)", _vm.SkipPillText);
		Assert.Equal("Skip intro", _vm.SkipText);              // the Narrator name, unchanged
		Assert.Equal("18 seconds", _vm.SkipLengthName);       // its help text
		Assert.Equal("Hide Skip intro", MpvControlsViewModel.HideSkipNameFor(_vm.SkipText));

		Offer("Outro", 510, 600);
		Assert.Equal("Skip credits (1:30)", _vm.SkipPillText);
		Assert.Equal("1 minute 30 seconds", _vm.SkipLengthName);

		Offer("Recap", 0, 60);
		Assert.Equal("Skip recap (1:00)", _vm.SkipPillText);
		Assert.Equal("1 minute", _vm.SkipLengthName);
	}

	[Fact]
	public void APartThatRunsPastTheEnd_CountsOnlyToTheEnd()
	{
		Playing(durationSeconds: 600);
		Offer("Outro", 580, 900);   // a marker longer than the file
		Assert.Equal("Skip credits (0:20)", _vm.SkipPillText);
	}

	[Theory]
	[InlineData(10, 10)]        // no length
	[InlineData(10, 10.4)]      // under a second
	[InlineData(20, 10)]        // backwards
	public void NoLengthToSay_LeavesThePlainWords(double start, double end)
	{
		Playing();
		Offer("Intro", start, end);
		Assert.Equal("Skip intro", _vm.SkipPillText);
		Assert.Equal("", _vm.SkipLengthName);
	}

	[Theory]
	[InlineData(45, "Skip intro (0:45)", "45 seconds")]
	[InlineData(61, "Skip intro (1:01)", "1 minute 1 second")]
	[InlineData(600, "Skip intro (10:00)", "10 minutes")]
	[InlineData(3725, "Skip intro (1:02:05)", "1 hour 2 minutes")]
	public void Lengths_ReadAsAClockOnThePill_AndAsWordsForNarrator(int seconds, string pill, string name)
	{
		var length = MpvControlsViewModel.SkipLength(0, Ticks(seconds));
		Assert.Equal(pill, MpvControlsViewModel.SkipPillTextFor("Skip intro", length));
		Assert.Equal(name, MpvControlsViewModel.LengthName(length!.Value));
	}

	[Fact]
	public void ALengthPastThreeHours_IsNotARealPart()
	{
		Assert.Null(MpvControlsViewModel.SkipLength(0, Ticks(3 * 3600 + 1)));
		Assert.Equal("Skip extra", MpvControlsViewModel.SkipPillTextFor("Skip extra", null));
	}

	/// <summary>The pill's text is the length's, its Narrator name the plain words with the length as help text.</summary>
	[Fact]
	public void ThePlayerBar_ShowsTheLength_AndNarratorHearsIt()
	{
		var xaml = ClearPaths.Text("FluentFin", "Controls", "MpvPlayerControls.xaml");
		Assert.Contains("Text=\"{x:Bind Controls.SkipPillText, Mode=OneWay}\"", xaml);
		Assert.Contains("AutomationProperties.HelpText=\"{x:Bind Controls.SkipLengthName, Mode=OneWay}\"", xaml);
		Assert.Contains("AutomationProperties.Name=\"{x:Bind Controls.SkipText, Mode=OneWay}\"", xaml);
	}
}
