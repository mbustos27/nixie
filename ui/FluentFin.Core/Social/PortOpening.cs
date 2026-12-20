using System.Text.Json;

namespace FluentFin.Core.Social;

/// <summary>What asks a router to forward a port. Mono.Nat in the app; a fake in tests.</summary>
public interface IPortOpener
{
	/// <summary>True when the router took the mapping.</summary>
	Task<bool> OpenAsync(int port, CancellationToken cancel);

	/// <summary>Removes the mapping; true when it is gone or was not there.</summary>
	Task<bool> CloseAsync(int port, CancellationToken cancel);
}

/// <summary>
/// Nixie 1.19 (social, Watch together, Beta): the optional router port for a hosted party. Off unless Settings says so (nothing then talks
/// to the router). The port is written to a small file before the router is asked, so a crash or a power cut leaves a note: the next start
/// removes that mapping first (<see cref="CleanUpAsync"/>), whatever the setting says now. A party that ends, a switch turned off while
/// the router was being asked, and closing Nixie all close it.
/// </summary>
public sealed class PortOpening(IPortOpener opener, string statePath, Func<bool> enabled)
{
	/// <summary>The app's one (set at start); the settings page closes through it.</summary>
	public static PortOpening? Current { get; set; }

	private readonly object _lock = new();
	private int? _open;

	public int? OpenPort => _open;

	/// <summary>At start: a mapping left by the last run (a crash) is removed. Never throws.</summary>
	public async Task CleanUpAsync(CancellationToken cancel = default)
	{
		try
		{
			if (!File.Exists(statePath))
			{
				return;
			}

			var left = JsonSerializer.Deserialize<State>(File.ReadAllText(statePath));
			if (left is { Port: >= 1024 and <= 65535 })
			{
				if (!await opener.CloseAsync(left.Port, cancel).ConfigureAwait(false))
				{
					return; // the router did not answer: the note stays for the next start
				}
			}

			File.Delete(statePath);
		}
		catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or OperationCanceledException)
		{
		}
	}

	/// <summary>Opens the port when the setting is on. Null when off (nothing was asked), else whether the router took it.</summary>
	public async Task<bool?> OpenAsync(int port, CancellationToken cancel = default)
	{
		if (!enabled())
		{
			return null;
		}

		try
		{
			File.WriteAllText(statePath, JsonSerializer.Serialize(new State(port)));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return false; // no note, no mapping: it could not be removed after a crash
		}

		var ok = await opener.OpenAsync(port, cancel).ConfigureAwait(false);
		if (!ok)
		{
			TryDeleteNote();
			return false;
		}

		lock (_lock)
		{
			_open = port;
		}

		if (!enabled())
		{
			Close(); // turned off while the router was being asked
			return null;
		}

		return true;
	}

	/// <summary>Like <see cref="Close"/>, off the caller's thread (a button or a socket must not wait up to 8 s for a router). Closing Nixie uses <see cref="Close"/> itself.</summary>
	public void CloseInBackground() => _ = Task.Run(Close);

	/// <summary>Removes the mapping (a party ended, Nixie closes, the switch went off). Safe any number of times.</summary>
	public void Close()
	{
		int? port;
		lock (_lock)
		{
			port = _open;
			_open = null;
		}

		if (port is not { } p)
		{
			return;
		}

		try
		{
			if (opener.CloseAsync(p, new CancellationTokenSource(TimeSpan.FromSeconds(8)).Token).GetAwaiter().GetResult())
			{
				TryDeleteNote();
			}
		}
		catch (OperationCanceledException)
		{
			// the note stays: the next start removes it
		}
	}

	private void TryDeleteNote()
	{
		try
		{
			File.Delete(statePath);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	private sealed record State(int Port);
}
