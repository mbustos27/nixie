namespace FluentFin.Core.Accessibility;

/// <summary>
/// Nixie 1.22 (accessibility): whether a line that changed is worth saying to Narrator. A line marked as a live region says
/// nothing by itself in WinUI: the app raises an event when its content changes (Microsoft's sample: "a LiveRegionChanged
/// event must be raised in code-behind"). This keeps that event to once per piece of news:
/// what the line showed when it first appeared is not news (Narrator reads a page or a window as it opens), the same words
/// again are not news, and a line that emptied or went away says nothing, after which the same words are news again.
/// </summary>
public sealed class SpokenOnce
{
	private string _last = "";
	private bool _seeded;

	/// <summary>What the line shows as it first appears: known, not said.</summary>
	public void Seed(string? text, bool shown)
	{
		_seeded = true;
		_last = Words(text, shown);
	}

	/// <summary>The line's text or its showing changed: true when Narrator should hear it now.</summary>
	public bool ShouldSay(string? text, bool shown)
	{
		var now = Words(text, shown);
		if (!_seeded)
		{
			Seed(text, shown);
			return false;
		}

		if (now.Length == 0 || now == _last)
		{
			_last = now;
			return false;
		}

		_last = now;
		return true;
	}

	private static string Words(string? text, bool shown) => shown ? (text ?? "").Trim() : "";
}
