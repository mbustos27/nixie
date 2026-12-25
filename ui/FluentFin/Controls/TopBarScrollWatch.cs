using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.23.6 (the overlap hunt's CL-1 and CI-2): tells the shell whether the page under the top bar has scrolled away from its
/// top (<see cref="TopBarChrome.IsScrolledUnder"/>). A page whose art runs under the bar (<see cref="TopBar.ExtendsUnderProperty"/>)
/// gets the bar's hero look, which suits the art alone: once the page scrolls, its text and cards pass under the bar. The shell
/// follows one page at a time (the one shown) and lets the last one go on every navigation, so a page left keeps no handler here.
/// The page's scroller is the first one that scrolls up and down, nearest the page's root (a ScrollViewer or a ScrollView); a row
/// that scrolls sideways is never it.
/// </summary>
internal sealed class TopBarScrollWatch(Action<bool> report)
{
	/// <summary>How deep under the page its scroller is looked for (a page's own scroller is a few levels down; a card's is not it).</summary>
	internal const int Depth = 10;

	/// <summary>How many layout passes a page gets to bring its scroller (a view loaded late).</summary>
	internal const int Tries = 40;

	private FrameworkElement? _page;
	private ScrollViewer? _viewer;
	private ScrollView? _view;
	private bool _scrolled;
	private int _tries;

	/// <summary>The page shown now, or null for a page that starts below the bar (nothing of it passes under the bar).</summary>
	public void Follow(object? page)
	{
		if (ReferenceEquals(page, _page) && page is not null)
		{
			Read(); // the same page again (the bar came back after full screen): where it is now
			return;
		}

		Release();
		Report(false);
		if (page is not FrameworkElement element)
		{
			return;
		}

		_page = element;
		_tries = 0;
		element.LayoutUpdated += OnLayoutUpdated;
		Attach();
	}

	private void Release()
	{
		if (_page is not null)
		{
			_page.LayoutUpdated -= OnLayoutUpdated;
			_page = null;
		}

		if (_viewer is not null)
		{
			_viewer.ViewChanged -= OnViewerChanged;
			_viewer = null;
		}

		if (_view is not null)
		{
			_view.ViewChanged -= OnViewChanged;
			_view = null;
		}
	}

	private void OnLayoutUpdated(object? sender, object e) => Attach();

	private void Attach()
	{
		if (_page is not { } page || _viewer is not null || _view is not null)
		{
			return;
		}

		var found = Find(page);
		if (found is ScrollViewer viewer)
		{
			_viewer = viewer;
			viewer.ViewChanged += OnViewerChanged;
		}
		else if (found is ScrollView view)
		{
			_view = view;
			view.ViewChanged += OnViewChanged;
		}

		if (found is not null || ++_tries >= Tries)
		{
			page.LayoutUpdated -= OnLayoutUpdated;
		}

		Read();
	}

	private void OnViewerChanged(object? sender, ScrollViewerViewChangedEventArgs e) => Read();

	private void OnViewChanged(ScrollView sender, object args) => Read();

	private void Read()
	{
		var offset = _viewer?.VerticalOffset ?? _view?.VerticalOffset ?? 0;
		Report(TopBarChrome.IsScrolledUnder(offset, _scrolled));
	}

	private void Report(bool scrolled)
	{
		if (_scrolled != scrolled)
		{
			_scrolled = scrolled;
			report(scrolled);
		}
	}

	/// <summary>The first element under <paramref name="root"/>, level by level, that scrolls up and down.</summary>
	internal static DependencyObject? Find(DependencyObject root)
	{
		var level = new List<DependencyObject> { root };
		for (var depth = 0; depth <= Depth && level.Count > 0; depth++)
		{
			var next = new List<DependencyObject>();
			foreach (var node in level)
			{
				if (node is ScrollViewer { VerticalScrollMode: not ScrollMode.Disabled } viewer && viewer.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled)
				{
					return viewer;
				}

				if (node is ScrollView { VerticalScrollMode: not ScrollingScrollMode.Disabled } view)
				{
					return view;
				}

				for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
				{
					next.Add(VisualTreeHelper.GetChild(node, i));
				}
			}

			level = next;
		}

		return null;
	}
}
