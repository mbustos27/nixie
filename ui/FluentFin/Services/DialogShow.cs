namespace FluentFin.Services;

/// <summary>Nixie 1.23: a dialog's view model is disposed whatever its showing does.</summary>
public static class DialogShow
{
	/// <summary>
	/// Runs <paramref name="show"/> and disposes <paramref name="viewModel"/> after it, also when the show throws: WinUI shows one
	/// dialog at a time and throws for a second, and the dispose after the show was skipped then, so the view model stayed hooked
	/// to what it listens to.
	/// </summary>
	public static async Task<T> ThenDispose<T>(object? viewModel, Func<Task<T>> show)
	{
		try
		{
			return await show();
		}
		finally
		{
			(viewModel as IDisposable)?.Dispose();
		}
	}
}