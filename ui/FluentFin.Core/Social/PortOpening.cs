using System.Text.Json;

namespace FluentFin.Core.Social;

/// <summary>What asks a router to forward a port. Mono.Nat in the app; a fake in tests.</summary>
public interface IPortOpener
{
	/// <summary>Asks for <paramref name="outside"/> on the router to lead to <paramref name="port"/> here. The outside port the router gave, which can be another one; null when it gave none.</summary>
	Task<int?> OpenAsync(int port, int outside, CancellationToken cancel);

	/// <summary>Removes the mapping; true when it is gone or was not there.</summary>
	Task<bool> CloseAsync(int port, int outside, CancellationToken cancel);
}

/// <summary>
/// Nixie 1.19 (social, Watch together, Beta): the optional router port for a hosted party. Off unless Settings says so (nothing then talks
/// to the router). The port is written to a small file before the router is asked, so a crash or a power cut leaves a note: the next start
/// removes that mapping first (<see cref="CleanUpAsync"/>), whatever the setting says now. A party that ends, a switch turned off while
/// the router was being asked, and closing Nixie all close it.
/// </summary>
public sealed class PortOpening(IPortOpener opener, string statePath, Func<bool> enabled, TimeSpan? renewEvery = null) : IDisposable
{
	/// <summary>The app's one (set at start); the settings page closes through it.</summary>
	public static PortOpening? Current { get; set; }

	/// <summary>A router's lease is two hours; the mapping is asked for again before it runs out.</summary>
	public static readonly TimeSpan RenewEvery = TimeSpan.FromHours(1);

	private readonly object _lock = new();

	/// <summary>One router conversation at a time: an open and a close never overlap, whatever started them.</summary>
	private readonly SemaphoreSlim _gate = new(1, 1);
	private Timer? _renew;

	/// <summary>The mappings believed open: port and the number of the open that made it (a close made for an earlier party must not take down the next one's, on the same port).</summary>
	private readonly Dictionary<int, long> _open = [];

	/// <summary>The router's own port for each of ours, where it gave another one.</summary>
	private readonly Dictionary<int, int> _outside = [];
	private long _opens;
	private KeyValuePair<int, long>? _opening; // the port the router is being asked for right now
	private int? _lastPort;

	public int? OpenPort
	{
		get
		{
			lock (_lock)
			{
				return _lastPort is { } p && _open.ContainsKey(p) ? p : _open.Keys.Cast<int?>().FirstOrDefault();
			}
		}
	}

	/// <summary>The port a friend on the internet reaches <paramref name="port"/> at: the same one, unless the router gave another.</summary>
	public int OutsideOf(int port)
	{
		lock (_lock)
		{
			return _outside.GetValueOrDefault(port, port);
		}
	}

	/// <summary>At start: a mapping left by the last run (a crash) is removed. Never throws.</summary>
	public async Task CleanUpAsync(CancellationToken cancel = default)
	{
		try
		{
			await _gate.WaitAsync(cancel).ConfigureAwait(false);
			try
			{
				if (!File.Exists(statePath))
				{
					return;
				}

				var left = JsonSerializer.Deserialize<State>(File.ReadAllText(statePath));
				foreach (var port in (left?.Ports ?? []).Append(left?.Port ?? 0).Where(p => p is >= 1024 and <= 65535).Distinct())
				{
					if (!await opener.CloseAsync(port, left?.Outside?.GetValueOrDefault(port, port) ?? port, cancel).ConfigureAwait(false))
					{
						return; // the router did not answer: the note stays for the next start
					}
				}

				File.Delete(statePath);
			}
			finally
			{
				_gate.Release();
			}
		}
		catch (Exception)
		{
			// the note stays; the next start tries again
		}
	}

	/// <summary>Opens the port when the setting is on. Null when off (nothing was asked), else whether the router took it.</summary>
	public async Task<bool?> OpenAsync(int port, CancellationToken cancel = default)
	{
		if (!enabled())
		{
			return null;
		}

		int? given;
		long generation;
		await _gate.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			try
			{
				WriteNote(port);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				return false; // no note, no mapping: it could not be removed after a crash
			}

			lock (_lock)
			{
				generation = ++_opens;
				_opening = new(port, generation);
			}

			try
			{
				given = await opener.OpenAsync(port, port, cancel).ConfigureAwait(false);
			}
			catch (Exception)
			{
				// the router may have taken it before the fault: the note stays and Close tries to remove it
				lock (_lock)
				{
					_open[port] = generation;
					_lastPort = port;
				}

				return false;
			}

			if (given is not { } outside)
			{
				lock (_lock)
				{
					if (_open.Count == 0)
					{
						TryDeleteNote();
					}
				}

				return false;
			}

			Keep(port, outside);
			lock (_lock)
			{
				_open[port] = generation;
				_lastPort = port;
				_renew?.Dispose();
				_renew = new Timer(_ => Renew(), null, renewEvery ?? RenewEvery, renewEvery ?? RenewEvery);
			}
		}
		finally
		{
			lock (_lock)
			{
				_opening = null;
			}

			_gate.Release();
		}

		if (!enabled())
		{
			Close(); // turned off while the router was being asked
			return null;
		}

		return true;
	}

	/// <summary>Remembers the router's port, on disk too when it isn't ours: a crash must be able to remove the right one.</summary>
	private void Keep(int port, int outside)
	{
		lock (_lock)
		{
			if (_outside.GetValueOrDefault(port, port) == outside)
			{
				return;
			}

			_outside[port] = outside;
		}

		try
		{
			WriteNote(port);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// the note without it still names our port, which is what NAT-PMP removes by
		}
	}

	private void WriteNote(int port)
	{
		lock (_lock)
		{
			File.WriteAllText(statePath, JsonSerializer.Serialize(new State(port, [.. _open.Keys.Append(port).Distinct()], _outside.Count == 0 ? null : _outside)));
		}
	}

	private void Renew()
	{
		try
		{
			if (!_gate.Wait(0))
			{
				return; // a close or an open is talking to the router
			}

			try
			{
				int[] ports;
				lock (_lock)
				{
					ports = [.. _open.Keys];
				}

				foreach (var port in ports.Where(_ => enabled()))
				{
					if (opener.OpenAsync(port, OutsideOf(port), new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token).GetAwaiter().GetResult() is { } outside)
					{
						Keep(port, outside);
					}
				}
			}
			finally
			{
				_gate.Release();
			}
		}
		catch (Exception)
		{
			// the next hour asks again
		}
	}

	/// <summary>
	/// Like <see cref="Close"/>, off the caller's thread (a button or a socket must not wait up to 8 s for a router), and tried again once if the
	/// router says no. It closes the mappings that are open NOW, and the one the router is being asked for (the friend can be in before it answers): one asked for after this call (the next party's) is left alone. Closing Nixie uses <see cref="Close"/> itself.
	/// </summary>
	public void CloseInBackground()
	{
		KeyValuePair<int, long>[] mine;
		lock (_lock)
		{
			mine = _opening is { } asked ? [.. _open, asked] : [.. _open];
		}

		_ = Task.Run(() => CloseCore(2, mine));
	}

	/// <summary>Removes every mapping (the switch went off, Nixie closes). Safe any number of times; never throws.</summary>
	public void Close() => CloseCore(1, null);

	private void CloseCore(int attempts, KeyValuePair<int, long>[]? only)
	{
		try
		{
			if (!_gate.Wait(TimeSpan.FromSeconds(10)))
			{
				return; // the router is busy with something else for too long: the note stays, the next start removes it
			}

			try
			{
				KeyValuePair<int, long>[] todo;
				lock (_lock)
				{
					todo = only ?? [.. _open];
				}

				foreach (var (port, generation) in todo)
				{
					CloseOne(port, generation, attempts);
				}

				lock (_lock)
				{
					if (_open.Count == 0)
					{
						_renew?.Dispose(); // nothing left to renew
						_renew = null;
						TryDeleteNote();
					}
					else if (only is null)
					{
						_renew?.Dispose(); // a close that could not finish: no more renewing; the note stays and the next start removes it
						_renew = null;
					}
				}
			}
			finally
			{
				_gate.Release();
			}
		}
		catch (Exception)
		{
			// never throws: this runs on a thread pool thread and at exit
		}
	}

	private void CloseOne(int port, long generation, int attempts)
	{
		for (var i = 0; i < attempts; i++)
		{
			lock (_lock)
			{
				if (!_open.TryGetValue(port, out var current) || current != generation)
				{
					return; // already closed, or opened again since by a later party: not this call's
				}
			}

			var gone = false;
			try
			{
				gone = opener.CloseAsync(port, OutsideOf(port), new CancellationTokenSource(TimeSpan.FromSeconds(8)).Token).GetAwaiter().GetResult();
			}
			catch (Exception)
			{
				// the router, the network or the library failed: counts as "not gone"
			}

			if (gone)
			{
				lock (_lock)
				{
					if (_open.TryGetValue(port, out var current) && current == generation)
					{
						_open.Remove(port);
						_outside.Remove(port);
					}
				}

				return;
			}

			if (i + 1 < attempts)
			{
				Thread.Sleep(TimeSpan.FromSeconds(2));
			}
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

	public void Dispose()
	{
		lock (_lock)
		{
			_renew?.Dispose();
			_renew = null;
		}
	}

	private sealed record State(int Port, List<int>? Ports = null, Dictionary<int, int>? Outside = null);
}
