// 1.22: a kept native session beside a Jellyfin sign-in ("Sign in to Silo too"), held at an address that may be another device
// on this network: it stays on this PC, nothing of it is sent, and the Settings card has the yes.
using FluentFin.Core.Settings;

namespace FluentFin.Core.Services;

public sealed partial class SiloSessions
{
	private sealed record KeptHeld(SavedServer Server, string Key, string JellyfinUrl, Guid UserId, string? SavedName, string SiloUrl);

	private KeptHeld? _held; // the kept session Restore left on this PC
	private KeptHeld? _chosen; // the one the person's yes put in use, this run: its network may be remembered

	/// <summary>The person said yes to this server's Silo address on this network, for this run (the app's rule; it also notes the network for the offer).</summary>
	public Action<SavedServer, string>? AllowAt { get; set; }

	/// <summary>Whether this network can be remembered for this server's Silo address now (a yes was given on it, and it has a name of its own).</summary>
	public Func<SavedServer, string, bool>? OffersAt { get; set; }

	/// <summary>Remembers this network for the server (saved). False: nothing was remembered.</summary>
	public Func<SavedServer, string, bool>? TrustAt { get; set; }

	/// <summary>The address of the kept session of <paramref name="key"/>'s sign-in that is held (not in use, nothing sent); null when none is.</summary>
	public string? HeldAddress(string key)
	{
		lock (_lock)
		{
			return _held is { } h && h.Key == key ? h.SiloUrl : null;
		}
	}

	/// <summary>The person's yes for the held session of <paramref name="key"/>'s sign-in: it is in use from now on. False: nothing was held, or it still is.</summary>
	public bool AllowHeld(string key)
	{
		KeptHeld? held;
		lock (_lock)
		{
			held = _held is { } h && h.Key == key ? h : null;
		}

		if (held is null)
		{
			return false;
		}

		AllowAt?.Invoke(held.Server, held.SiloUrl);
		Restore(held.Server, held.JellyfinUrl, held.UserId, held.SavedName);
		lock (_lock)
		{
			if (_current is not { } c || c.Key != key)
			{
				return false;
			}

			_chosen = held;
			return true;
		}
	}

	/// <summary>Whether the session the yes put in use (<see cref="AllowHeld"/>) is on a network that can be remembered now.</summary>
	public bool CanRememberNetwork(string key) => Chosen(key) is { } chosen && OffersAt?.Invoke(chosen.Server, chosen.SiloUrl) == true;

	/// <summary>Remembers this network for the session the yes put in use: the next start there restores it by itself.</summary>
	public bool RememberNetwork(string key)
	{
		if (Chosen(key) is not { } chosen || OffersAt?.Invoke(chosen.Server, chosen.SiloUrl) != true || TrustAt?.Invoke(chosen.Server, chosen.SiloUrl) != true)
		{
			return false;
		}

		Changed?.Invoke(this, EventArgs.Empty);
		return true;
	}

	private KeptHeld? Chosen(string key)
	{
		lock (_lock)
		{
			return _chosen is { } c && c.Key == key && _current is { } current && current.Key == key ? c : null;
		}
	}
}
