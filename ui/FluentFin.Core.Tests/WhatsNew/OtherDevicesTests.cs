using FluentFin.Core.WhatsNew;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests.WhatsNew;

/// <summary>Nixie 1.17 (On your other devices): whose sessions show, one row a device, and what each says.</summary>
public sealed class OtherDevicesTests
{
	private static readonly Guid Me = Guid.NewGuid();
	private static readonly DateTimeOffset Now = new(2026, 12, 21, 20, 0, 0, TimeSpan.Zero);
	private const string ThisPc = "this-pc";

	private static SessionInfoDto Session(string? device, string? name = "TV", double minutes = 10, bool paused = false, double ago = 0, Guid? user = null,
		BaseItemDto_Type type = BaseItemDto_Type.Movie, string id = "s", string? app = "Nixie for TV", double length = 100) => new()
	{
		Id = id, UserId = user ?? Me, DeviceId = device, DeviceName = name, Client = app, LastActivityDate = Now.AddMinutes(-ago),
		NowPlayingItem = new() { Id = Guid.NewGuid(), Name = "Copper Mine", Type = type, RunTimeTicks = TimeSpan.FromMinutes(length).Ticks },
		PlayState = new() { PositionTicks = TimeSpan.FromMinutes(minutes).Ticks, IsPaused = paused },
	};

	private static IReadOnlyList<OtherDevicePlay> Of(params SessionInfoDto[] sessions) => OtherDevices.Of(sessions, Me, ThisPc, Now);

	[Fact]
	public void A_play_on_the_tv_says_where_it_is()
	{
		var play = Assert.Single(Of(Session("tv", "Living room TV", minutes: 25)));
		Assert.Equal(("Living room TV", "Playing at 25:00", true), (play.Device, play.Status, play.CanContinue));
		Assert.Equal(25, play.Progress!.Value, 3);
	}

	[Fact]
	public void Other_users_sessions_without_a_user_and_this_pc_are_left_out() =>
		Assert.Empty(Of(Session("tv", user: Guid.NewGuid()), Session("tv", user: Guid.Empty), Session(ThisPc)));

	[Fact]
	public void Without_a_user_or_a_device_id_of_its_own_nothing_shows()
	{
		Assert.Empty(OtherDevices.Of([Session("tv", user: Guid.Empty)], Guid.Empty, ThisPc, Now));
		Assert.Empty(OtherDevices.Of([Session("tv")], Me, null, Now));
		Assert.Empty(OtherDevices.Of([Session("tv")], Me, "", Now));
	}

	[Fact]
	public void A_device_with_nothing_playing_has_no_row()
	{
		var idle = Session("tv");
		idle.NowPlayingItem = null;
		Assert.Empty(Of(idle));
	}

	[Fact]
	public void A_device_listed_twice_is_one_row_the_session_heard_from_last()
	{
		var play = Assert.Single(Of(Session("tv", minutes: 5, ago: 8, id: "a"), Session("tv", minutes: 40, ago: 0, id: "b")));
		Assert.Equal(TimeSpan.FromMinutes(40), play.Position);
	}

	[Fact]
	public void Sessions_without_a_device_id_are_told_apart_by_their_own()
	{
		Assert.Equal(2, Of(Session(null, id: "a"), Session("", id: "b")).Count);
	}

	[Theory]
	[InlineData(16, 1)]
	[InlineData(16.1, 0)]
	[InlineData(-30, 1)] // the server's clock ahead of this PC's
	public void A_session_gone_quiet_is_left_out(double ago, int rows) => Assert.Equal(rows, Of(Session("tv", ago: ago)).Count);

	[Fact]
	public void A_playback_report_keeps_a_session_and_no_time_at_all_does_not_hide_one()
	{
		var reporting = Session("tv", ago: 60);
		reporting.LastPlaybackCheckIn = Now;
		var unknown = Session("phone");
		unknown.LastActivityDate = null;
		Assert.Equal(2, Of(reporting, unknown).Count);
	}

	[Fact]
	public void Playing_comes_before_paused_and_a_report_does_not_move_the_rows()
	{
		string[] expected = ["Bedroom", "Phone", "Attic"];
		Assert.Equal(expected, Of(Session("1", "Phone", ago: 1), Session("2", "Attic", paused: true), Session("3", "Bedroom", ago: 5)).Select(x => x.Device));
		Assert.Equal(expected, Of(Session("1", "Phone", ago: 5), Session("2", "Attic", paused: true), Session("3", "Bedroom", ago: 1)).Select(x => x.Device));
	}

	[Theory]
	[InlineData("TV", "App", "TV")]
	[InlineData(" ", "App", "App")]
	[InlineData(null, null, "Another device")]
	public void A_device_always_has_a_name(string? name, string? app, string expected) => Assert.Equal(expected, Assert.Single(Of(Session("tv", name, app: app))).Device);

	[Fact]
	public void The_position_stays_in_the_title_and_may_be_missing()
	{
		Assert.Equal(TimeSpan.FromMinutes(100), Assert.Single(Of(Session("tv", minutes: 130))).Position);
		Assert.Equal(TimeSpan.Zero, Assert.Single(Of(Session("tv", minutes: -1))).Position);
		var bare = Session("tv", length: 0);
		bare.PlayState = null;
		var play = Assert.Single(Of(bare));
		Assert.Equal(("Playing", null, null), (play.Status, play.Progress, play.Position));

		var unsaid = Session("tv"); // a length, and no place: not the start
		unsaid.PlayState = new() { IsPaused = true };
		play = Assert.Single(Of(unsaid));
		Assert.Equal(("Paused", null, null, true), (play.Status, play.Progress, play.Position, play.CanContinue));
	}

	[Fact]
	public void Paused_past_an_hour() => Assert.Equal("Paused at 1:02:00", Assert.Single(Of(Session("tv", minutes: 62, paused: true))).Status);

	[Theory]
	[InlineData(BaseItemDto_Type.Episode, true)]
	[InlineData(BaseItemDto_Type.Video, true)]
	[InlineData(BaseItemDto_Type.TvChannel, false)]
	[InlineData(BaseItemDto_Type.Audio, false)]
	public void Continue_here_is_for_what_this_app_can_play_on(BaseItemDto_Type type, bool can) => Assert.Equal(can, Assert.Single(Of(Session("tv", type: type))).CanContinue);
}
