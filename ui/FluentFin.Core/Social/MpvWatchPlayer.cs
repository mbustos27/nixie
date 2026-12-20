using FluentFin.Core.Mpv;

namespace FluentFin.Core.Social;

/// <summary>Nixie 1.19 (social, Watch together, Beta): the mpv player's controls as the party's player. Only position, pause and speed pass.</summary>
public sealed class MpvWatchPlayer(MpvControlsViewModel controls, Func<string?> titleKey) : IWatchPlayer
{
	public TimeSpan Position => TimeSpan.FromTicks(controls.PositionNowTicks);

	public bool Paused => controls.IsPaused;

	public double Speed => controls.Speed;

	public string? TitleKey => titleKey();

	public Task SeekAsync(TimeSpan position) => controls.SeekTo(position.Ticks);

	public Task SetPausedAsync(bool paused) => controls.SetPausedForWatch(paused);

	public Task SetSpeedAsync(double speed) => controls.SetSpeedForWatch(speed);
}
