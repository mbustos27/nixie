using Microsoft.UI.Xaml;

namespace FluentFin.Helpers;

/// <summary>
/// Nixie 1.12.3 (the window hunt's W-M4): a call when the window's scale changes, as it does when the window moves to a monitor
/// with another scaling. Windows keeps the window's size in view pixels then, so nothing laid out changes size and no
/// SizeChanged comes, but anything kept in the window's physical pixels is wrong from then on: the top bar's click-through areas
/// (TitleBarControl) and the trailer theatre's (TrailerTheater) stayed at the old scale, so at 150 % the account and search
/// buttons' right parts dragged the window. Every <c>SetRegionRects</c> caller listens here (TitleBarTests).
/// </summary>
public static class ScaleWatch
{
	/// <summary><paramref name="changed"/> runs on the UI thread each time the scale of <paramref name="element"/>'s window changes while it is loaded.</summary>
	public static void Attach(FrameworkElement element, Action changed)
	{
		XamlRoot? root = null;
		var scale = 0.0;

		void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
		{
			if (App.IsClosing)
			{
				return;
			}

			var now = sender.RasterizationScale;
			if (Changed(scale, now))
			{
				scale = now;
				changed();
			}
			else if (scale <= 0)
			{
				scale = now;
			}
		}

		element.Loaded += (_, _) =>
		{
			if (root is not null)
			{
				root.Changed -= OnRootChanged;
			}

			root = element.XamlRoot;
			if (root is not null)
			{
				scale = root.RasterizationScale;
				root.Changed += OnRootChanged;
			}
		};
		element.Unloaded += (_, _) =>
		{
			if (root is not null)
			{
				root.Changed -= OnRootChanged;
				root = null;
			}
		};
	}

	/// <summary>Whether the scale went from <paramref name="before"/> (known) to another one.</summary>
	public static bool Changed(double before, double now) => before > 0 && now > 0 && Math.Abs(before - now) > 0.001;
}
