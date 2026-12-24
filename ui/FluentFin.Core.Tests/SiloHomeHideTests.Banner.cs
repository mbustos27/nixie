using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.4 (the 1.23.3 review's m3): Home's banner on a native Silo sign-in when the Continue Watching section's read gets no answer.
/// Since 1.23.3 that one read gives both rows on a profile with no Next Up row of Silo's own, so both were unread and Home said "Can't
/// reach the server" although Silo had just answered the list of sections; 1.23.2 said "Some of Home couldn't be loaded". A server that
/// answers nothing still reads "Can't reach", in both modes.
/// </summary>
public sealed partial class SiloHomeHideTests
{
	private const string SectionsList = "/api/v2/home/sections?";

	/// <summary>Silo gives no answer (a connection that fails) to the paths that start so; the others are answered as before.</summary>
	private void NoAnswerTo(params string[] starts)
	{
		var answer = _silo.Answer;
		_silo.Answer = (method, path, body) => starts.Any(x => path.StartsWith(x, StringComparison.Ordinal))
			? throw new SiloException(SiloFailure.Unreachable)
			: answer(method, path, body);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task OnlyTheContinueWatchingSectionsReadUnanswered_SaysSomeOfHomeCouldntBeLoaded_OverTheSavedRows(bool combined)
	{
		_combined = combined;
		var first = await Home(); // the page is saved
		Assert.False(first.State.HasProblem);
		Assert.Equal((2, 2), (first.ContinueItems.Count, first.NextUpItems.Count));

		NoAnswerTo($"/api/v2/home/sections/{Section}/items"); // the list of sections is answered, and in the separate mode Next up's own row too
		_clock.Advance(TimeSpan.FromHours(1)); // Home asks again
		var home = await Home();

		Assert.Equal(2, _silo.Paths.Count(x => x.Contains($"/home/sections/{Section}/items", StringComparison.Ordinal))); // it was asked again
		Assert.True(home.State.IsLoaded);
		Assert.True(home.State.HasProblem); // the banner, with Try again, over the page
		Assert.Equal("Some of Home couldn't be loaded", home.State.Title);
		Assert.Contains("Check this PC's connection, then select Try again.", home.State.Message, StringComparison.Ordinal);
		Assert.DoesNotContain("Can't reach", home.State.Title + home.State.Message, StringComparison.Ordinal);
		Assert.Equal((2, 2), (home.ContinueItems.Count, home.NextUpItems.Count)); // what was saved stays on the page
		Assert.True(home.HasContinueItems && home.HasNextUpItems);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task AServerThatAnswersNothing_StillSaysItCantReachTheServer_OverTheSavedRows(bool combined)
	{
		_combined = combined;
		var first = await Home();
		Assert.False(first.State.HasProblem);

		NoAnswerTo("/"); // nothing is answered: the list of sections neither
		_clock.Advance(TimeSpan.FromHours(1));
		var home = await Home();

		Assert.True(home.State.IsLoaded);
		Assert.True(home.State.HasProblem);
		Assert.StartsWith("Can't reach ", home.State.Title, StringComparison.Ordinal);
		Assert.Equal("Home shows what was saved on this PC. Check this PC's connection, then select Try again.", home.State.Message);
		Assert.Equal((2, 2), (home.ContinueItems.Count, home.NextUpItems.Count));
	}

	[Fact]
	public async Task TheListOfSectionsAnsweredAndBothRowsReadsUnanswered_IsAPartOfHome_NotAServerOutOfReach()
	{
		// the separate mode, both of its rows' reads unanswered after Silo answered the list: Silo was reached in this very load
		var first = await Home();
		Assert.False(first.State.HasProblem);

		NoAnswerTo("/api/v2/home/sections/");
		_clock.Advance(TimeSpan.FromHours(1));
		var home = await Home();

		Assert.True(home.State.HasProblem);
		Assert.Equal("Some of Home couldn't be loaded", home.State.Title);
		Assert.Equal((2, 2), (home.ContinueItems.Count, home.NextUpItems.Count));
	}

	[Fact]
	public async Task AReadSilosAnswered_IsNotedInTheWorksTrace_AndOneUnansweredIsNot()
	{
		_combined = true;
		var trace = AnswerTrace.Begin();
		Assert.False(trace.SawAnswerRead);

		NoAnswerTo("/");
		Assert.Null(await _client.GetContinueWatching());
		Assert.True(trace.SawNoAnswer);
		Assert.False(trace.SawAnswerRead);

		_silo.Answer = Answer;
		Assert.NotNull(await _client.GetContinueWatching());
		Assert.True(trace.SawAnswerRead);
	}
}
