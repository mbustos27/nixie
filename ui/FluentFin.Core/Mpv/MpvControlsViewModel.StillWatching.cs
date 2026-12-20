using CommunityToolkit.Mvvm.ComponentModel;

namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.15 ("Still watching?"): the controls' part of it. <see cref="StillWatchingRule"/> decides (pure); this holds the next
/// episode, shows the prompt, and ends playback when nobody answers.
/// <list type="number">
/// <item>Due: when the Next pill would show (the credits, or the last 30-40 s) and the rule says ask, the backend's auto-play is
/// held off (the cancel path's <c>set_auto_play false</c>, <c>_autoPlayHeldOff</c>) and the prompt shows in the pill's place.
/// The episode plays on. Any input before its end withdraws the prompt: the rule is no longer due and the hold is released.</item>
/// <item>Asking: a few seconds before the end the video is paused on its last picture and the 30 s count starts.
/// Continue (or any key or click but Stop, Esc, a gamepad's B and 0) plays the next episode now and starts the count again.</item>
/// <item>Stop, Esc, B, 0 or no answer in 30 s: playback ends, nothing more starts, and the page goes to the next episode's page.</item>
/// </list>
/// </summary>
public sealed partial class MpvControlsViewModel
{
	/// <summary>What the prompt says.</summary>
	public const string StillWatchingText = "Still watching?";

	private readonly StillWatchingRule _still = new(StillWatchingRule.ParseTest(Environment.GetEnvironmentVariable(StillWatchingRule.TestVariable), AppVersion.IsReleasePackage));

	/// <summary>The viewer pressed Next or Previous on this item (not the player moving on by itself): that episode does not count as "by itself".</summary>
	private bool _userMoved;

	private DateTimeOffset _userMovedAt;

	/// <summary>
	/// How long a press of Next or Previous stays "the viewer's own move". A refused or failed Next brings no item event to clear it,
	/// and the episode that then starts by itself (or from another client) must not be counted as picked.
	/// </summary>
	public static readonly TimeSpan UserMoveWindow = TimeSpan.FromSeconds(30);

	private void MarkUserMoved()
	{
		_userMoved = true;
		_userMovedAt = _now();
	}

	/// <summary>The prompt shows (while the episode plays out, and while it asks).</summary>
	[ObservableProperty]
	public partial bool IsStillPromptVisible { get; set; }

	/// <summary>Seconds left to answer while it asks (the video is paused at its end); null while the episode still plays.</summary>
	[ObservableProperty]
	public partial int? StillSecondsLeft { get; set; }

	/// <summary>How much of the answer time has run, 0 to 1.</summary>
	[ObservableProperty]
	public partial double StillProgress { get; set; }

	/// <summary>The prompt's words for Narrator and the tooltip.</summary>
	public string StillPromptName => StillSecondsLeft is int left
		? $"{StillWatchingText} Playback stops in {left} {(left == 1 ? "second" : "seconds")}."
		: StillWatchingText;

	partial void OnStillSecondsLeftChanged(int? value) => OnPropertyChanged(nameof(StillPromptName));

	partial void OnIsStillPromptVisibleChanged(bool value)
	{
		OnPropertyChanged(nameof(AnythingVisible));
		OnPropertyChanged(nameof(ShowsNextPill));
	}

	/// <summary>The viewer asked to be asked (Settings &gt; Playback, "Ask if I'm still watching"; on by default). Turned off, a prompt up goes at once.</summary>
	public bool AskStillWatching
	{
		get => _askStill;
		set
		{
			if (_askStill == value)
			{
				return;
			}

			_askStill = value;
			if (!value)
			{
				WithdrawStill(playOn: true);
			}
		}
	}

	private bool _askStill = true;

	/// <summary>The next episode's id, for the page that goes to its page when the viewer stops (null: the page goes back).</summary>
	public Action<string?>? StillStopped { get; set; }

	/// <summary>
	/// The question's own history for the log, counts and seconds only (never a title or an address): "asked after 3 episodes, quiet 66
	/// min", "answered Continue after 12 s", "no answer after 30 s". Set by the page.
	/// </summary>
	public Action<string>? StillLog { get; set; }

	/// <summary>The rule, for the tests.</summary>
	public StillWatchingRule StillRule => _still;

	private DateTimeOffset? _askedAt;

	/// <summary>The prompt is up and the video has been paused on its last picture: the count runs.</summary>
	public bool IsStillAsking => _askedAt is not null;

	private TimeSpan StillAnswerTime => _still.Current.Prompt;

	/// <summary>How long before an episode's end it stops to ask (the backend plays on by itself at its end).</summary>
	public static readonly TimeSpan StillPauseBeforeEnd = TimeSpan.FromSeconds(3);

	/// <summary>Called as an item starts (OnItem). Another item: counted, and any prompt for the last one is gone.</summary>
	private void StillItemStarted(bool another)
	{
		if (!another)
		{
			return;
		}

		var byItself = !(_userMoved && _now() - _userMovedAt < UserMoveWindow);
		_userMoved = false;
		_askedAt = null;
		IsStillPromptVisible = false;
		StillSecondsLeft = null;
		StillProgress = 0;
		if (_isEpisode)
		{
			_still.EpisodeStarted(byItself, _now());
		}
		else
		{
			_still.Reset();
		}
	}

	/// <summary>
	/// Any input but the pointer moving: a key, a click, a gamepad press, a media key, a control. The page's key router and the
	/// controls call it; it is the only way the rule hears of the viewer.
	/// </summary>
	public void NoteInput()
	{
		_still.Input(_now());
		UpdateStill();
	}

	/// <summary>A press that is not Stop while the prompt asks: Continue.</summary>
	public bool StillAnswerable => IsStillPromptVisible;

	private bool StillDue => AutoPlay && _nextItemId is not null && _still.Due(_askStill, _isEpisode, _now());

	/// <summary>Heartbeat of the prompt's own rules: shown and withdrawn with the Next pill, the video stopped at its end, the count.</summary>
	private void UpdateStill()
	{
		if (IsStillPromptVisible)
		{
			if (!IsNextPromptVisible || (_askedAt is null && !StillDue))
			{
				// the pill went (a seek back) or the viewer pressed something while the episode still played: nobody needs asking
				WithdrawStill(playOn: _askedAt is not null);
			}

			return;
		}

		if (IsNextPromptVisible && CanNext && !IsOpening && StillDue)
		{
			BeginStill();
		}
	}

	/// <summary>The pill is about to show (<paramref name="pillComes"/>): when the rule says ask, the prompt comes in its place.</summary>
	private void MayAskStill(bool pillComes)
	{
		if (pillComes && !IsStillPromptVisible && !IsOpening && StillDue)
		{
			BeginStill();
		}
	}

	private void BeginStill()
	{
		// hold the next episode off through the cancel path; the backend ends this item with nothing after it
		if (_nextAutoPlay)
		{
			_autoPlayHeldOff = true;
			_nextAutoPlay = false;
			_ = _send(Bridge.Commands.SetAutoPlay, BridgeCommands.AutoPlay(false));
		}

		IsStillPromptVisible = true;
		OnPropertyChanged(nameof(ShowsNextPill));
		UpdateCountdown();
	}

	/// <summary>Whether the Next pill itself shows: not under the prompt that takes its place.</summary>
	public bool ShowsNextPill => IsNextPromptVisible && !IsStillPromptVisible;

	/// <summary>Called by the heartbeat: the video stops at its end for the question, and the count runs.</summary>
	private void TickStill(DateTimeOffset now)
	{
		UpdateStill();
		if (!IsStillPromptVisible)
		{
			return;
		}

		if (_askedAt is null)
		{
			if (DurationTicks > 0 && DurationTicks - PositionTicks <= StillPauseBeforeEnd.Ticks)
			{
				_askedAt = now;
				StillLog?.Invoke($"asked after {_still.Episodes} episodes, quiet {(int)_still.QuietFor(now).TotalMinutes} min");
				if (!IsPaused)
				{
					_ = _send(Bridge.Commands.Pause, null);
				}

				ShowControls();
			}
			else
			{
				return;
			}
		}

		var spent = now - _askedAt.Value;
		var left = StillAnswerTime - spent;
		StillSecondsLeft = Math.Max(0, (int)Math.Ceiling(left.TotalSeconds));
		StillProgress = Math.Clamp(spent / StillAnswerTime, 0, 1);
		if (left <= TimeSpan.Zero)
		{
			StopWatching($"no answer after {(int)StillAnswerTime.TotalSeconds} s");
		}
	}

	private void ShowControls()
	{
		ControlsVisible = true;
		CursorHidden = false;
	}

	/// <summary>
	/// Continue. While the episode still plays: the prompt goes and the episode plays on (its next one starts by itself, the count
	/// from nothing). Asking: the next episode plays now.
	/// </summary>
	public Task ContinueWatching()
	{
		if (!IsStillPromptVisible)
		{
			return Task.CompletedTask;
		}

		var asking = _askedAt is not null;
		var now = _now();
		_still.Input(now);
		_still.Continued(now);
		StillLog?.Invoke(asking ? $"answered Continue after {(int)(now - _askedAt!.Value).TotalSeconds} s" : "answered Continue before the end");
		// asking: Next goes first with the backend's hold still on (the item has 3 s left and must not end by itself, nor be skipped by
		// a Next that lands late); the hold is released by the next item's own `item` event
		WithdrawStill(playOn: false, keepHold: asking);
		if (!asking)
		{
			return Task.CompletedTask;
		}

		_advanceSent = true;
		_userMoved = false; // it is the prompt's own next, the player moving on: it counts as one
		_ = _send(Bridge.Commands.Unpause, null);
		return _send(Bridge.Commands.Next, null);
	}

	/// <summary>Stop, Esc, a gamepad's B, 0 or no answer: playback ends here and nothing more starts.</summary>
	public void StopWatching() => StopWatching("stopped by the viewer");

	private void StopWatching(string how)
	{
		if (!IsStillPromptVisible)
		{
			return;
		}

		StillLog?.Invoke(how);

		var next = _nextItemId;
		_askedAt = null;
		IsStillPromptVisible = false;
		StillSecondsLeft = null;
		_still.Reset();
		if (StillStopped is { } stopped)
		{
			stopped(next);
		}
		else
		{
			_ = _send(Bridge.Commands.Stop, null);
		}
	}

	/// <summary>The item ended under the question (the pause came too late): that is the answer Stop.</summary>
	private void EndStill() => StopWatching("the item ended under the question");

	/// <summary>The prompt goes without asking anything (input, the switch off, another item); <paramref name="playOn"/>: a paused end plays the next one.</summary>
	private void WithdrawStill(bool playOn, bool keepHold = false)
	{
		if (!IsStillPromptVisible)
		{
			return;
		}

		var asking = _askedAt is not null;
		_askedAt = null;
		IsStillPromptVisible = false;
		StillSecondsLeft = null;
		StillProgress = 0;
		OnPropertyChanged(nameof(ShowsNextPill));
		// release the hold: the item moves on by itself as the viewer's choice says
		var advancing = asking && playOn && AutoPlay;
		if (_autoPlayHeldOff && !_countdownCancelled && !keepHold && !advancing)
		{
			_autoPlayHeldOff = false;
			_nextAutoPlay = AutoPlay;
			_ = _send(Bridge.Commands.SetAutoPlay, BridgeCommands.AutoPlay(AutoPlay));
		}

		if (asking && playOn && AutoPlay)
		{
			_advanceSent = true;
			_ = _send(Bridge.Commands.Unpause, null);
			_ = _send(Bridge.Commands.Next, null);
		}
	}
}
