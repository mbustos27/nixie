using System.Collections.Concurrent;
using FluentFin.Core.Social;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.11: a party that ends while another thread is at work in it. <c>The_players_chip_says_who_the_party_is_with_and_goes_when_it_ends</c>
/// failed once in a loaded run: the party ended on the link's thread while the tick (the timer's thread; the test's own here)
/// read it with no lock. Both ways it went wrong are staged here at the exact moment, with no timing:
/// <list type="bullet">
/// <item>the chip, read part way through the end, said who the party was still "connecting to";</item>
/// <item>a tick that had begun before the end wrote its line over the party's last one.</item>
/// </list>
/// </summary>
public sealed partial class WatchFlowTests
{
	private async Task<(Pc Sam, Pc Bob)> Watching()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Flow!.Pending is not null);
		Assert.Null(await bob.Flow!.JoinAsync());
		await Together(sam, bob);
		return (sam, bob);
	}

	[Fact]
	public async Task The_chip_read_while_the_party_is_taken_apart_is_none_on_both_sides()
	{
		var (sam, bob) = await Watching();
		Assert.Equal(("Watching with Bob", "Watching with Sam"), (sam.Session.ChipText, bob.Session.ChipText));
		// what a thread reading the chip sees once the party's link is gone and the rest is still being taken apart
		var (host, guest) = (new ConcurrentQueue<string>(), new ConcurrentQueue<string>());
		sam.Session.TakenApart = () => host.Enqueue(sam.Session.ChipText);
		bob.Session.TakenApart = () => guest.Enqueue(bob.Session.ChipText);

		sam.Session.Leave(null);
		await Ended(bob, "The watch party ended: Sam left.", bob);
		await Until(() => host.Count == 1 && guest.Count == 1);

		Assert.Equal([""], host); // not "Waiting for Bob"
		Assert.Equal([""], guest); // not "Connecting to Sam"
		Assert.Equal(("You left the watch party.", "The watch party ended: Sam left."), (sam.Session.Status, bob.Session.Status));
	}

	/// <summary>A player whose position is asked for by a tick: the first time once armed, <see cref="Then"/> runs (the party ends there, as on the link's thread).</summary>
	private sealed class AsksThen(IWatchPlayer inner) : IWatchPlayer
	{
		public Action? Then { get; set; }

		public TimeSpan Position
		{
			get
			{
				var then = Then;
				Then = null;
				then?.Invoke();
				return inner.Position;
			}
		}

		public bool Paused => inner.Paused;

		public double Speed => inner.Speed;

		public string? TitleKey => inner.TitleKey;

		public Task SeekAsync(TimeSpan position) => inner.SeekAsync(position);

		public Task SetPausedAsync(bool paused) => inner.SetPausedAsync(paused);

		public Task SetSpeedAsync(double speed) => inner.SetSpeedAsync(speed);
	}

	[Fact]
	public async Task A_party_that_ends_while_a_tick_is_at_work_keeps_its_last_line_and_stays_over()
	{
		var (sam, bob) = await Watching();
		await InStep(sam, bob);
		var player = new AsksThen(bob.Player);
		bob.Session.Player = player;
		var chips = new ConcurrentQueue<string>();
		using var line = new WatchPlayerLine(bob.Session, _ => { }, chips.Enqueue);
		Assert.Equal(["Watching with Sam"], chips);

		// the tick has read the party and is bringing the player into step when Sam's goodbye ends it
		player.Then = () => bob.Session.Leave("The watch party ended: Sam left.");
		bob.Session.Tick();

		Assert.Null(player.Then); // (the tick did get that far)
		Assert.Equal((false, "The watch party ended: Sam left."), (bob.Session.IsActive, bob.Session.Status)); // not "Playing with Sam. In sync."
		Assert.Equal(["Watching with Sam", ""], chips);
		Assert.Equal("The watch party ended: Sam left.", bob.Lines.Last()); // and nothing was said after it

		bob.Session.Tick(); // nor by a later tick
		Assert.Equal("The watch party ended: Sam left.", bob.Session.Status);
	}
}
