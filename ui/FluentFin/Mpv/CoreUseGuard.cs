namespace FluentFin.Mpv;

/// <summary>
/// Nixie 1.15 review (Major 3): a native handle read from another thread must not be destroyed under the read. Readers
/// <see cref="TryUse"/> it; the owner calls <see cref="CloseAndWait"/> before destroying: it refuses new readers at once and
/// waits (bounded) for those running.
/// </summary>
internal sealed class CoreUseGuard
{
	private readonly ReaderWriterLockSlim _lock = new(LockRecursionPolicy.NoRecursion);
	private volatile bool _closed;

	/// <summary>Runs <paramref name="read"/> while the handle cannot be destroyed; <paramref name="fallback"/> when it is closed.</summary>
	public T TryUse<T>(Func<T> read, T fallback)
	{
		if (_closed || !_lock.TryEnterReadLock(0))
		{
			return fallback;
		}

		try
		{
			return _closed ? fallback : read();
		}
		finally
		{
			_lock.ExitReadLock();
		}
	}

	/// <summary>No new reads; returns once the running ones are done, or after <paramref name="wait"/> (false then).</summary>
	public bool CloseAndWait(TimeSpan wait)
	{
		_closed = true;
		if (!_lock.TryEnterWriteLock(wait))
		{
			return false;
		}

		try
		{
			return true;
		}
		finally
		{
			_lock.ExitWriteLock();
		}
	}
}
