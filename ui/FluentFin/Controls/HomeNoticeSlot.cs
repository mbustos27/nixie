using FluentFin.Core;
using FluentFin.Core.Hints;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.12 (the 1.12 bug hunt, BH-112-M2 and m9): a Home page's notice (each theme's <c>NoticePanel</c>, after a removal or a hide) as
/// one of the window's <see cref="UndoNotices"/>: while it shows with an Undo, Ctrl+Z and the gamepad's X (1.12.2; Y until then) undo it when it is the newest
/// notice (the window's key handler), D-pad Down from the bottom row reaches its Undo, Left/Right/Up/B/Esc on it are
/// <see cref="NoticeFocus"/>'s, and it is drawn where no other notice is (<see cref="UndoNotices.BottomOf"/>). In the stack only while
/// its page is loaded (<see cref="Attach"/>, <see cref="Detach"/>): a notice of a page left behind owns no key.
/// </summary>
internal sealed class HomeNoticeSlot
{
	private readonly FrameworkElement _panel;
	private readonly Button _undo;
	private readonly Func<Task> _undoAction;
	private readonly Button _hide;
	private bool _attached;
	private HomeNotice? _notice;
	private HomeNotice? _said;

	/// <param name="panel">The notice (its <c>Margin</c> is set here: 24 a side, its place from the bottom).</param>
	/// <param name="undo">Its Undo button.</param>
	/// <param name="close">Its Close button.</param>
	/// <param name="undoAction">The page's Undo (the keyboard goes back with the card, as from the button).</param>
	/// <param name="hide">1.13 (clear): its "Don't show these again" (shown with Undo), and <paramref name="hideKind"/>, the page's.</param>
	public HomeNoticeSlot(FrameworkElement panel, Button undo, Button close, Func<Task> undoAction, Button hide, Action hideKind)
	{
		_panel = panel;
		_undo = undo;
		_undoAction = undoAction;
		_hide = hide;
		AutomationProperties.SetHelpText(hide, NoticeKinds.HideHelp(NoticeKinds.HomeRemoved));
		ToolTipService.SetToolTip(hide, NoticeKinds.HideHelp(NoticeKinds.HomeRemoved));
		hide.Click += (_, _) =>
		{
			// the kind goes off and the notice says so in its place (no Undo, so no button): the keyboard back where it came from, as after Close
			var hadFocus = HasFocus;
			hideKind();
			if (hadFocus)
			{
				_panel.DispatcherQueue.TryEnqueue(() => NoticeFocus.Back());
			}
		};
		panel.SizeChanged += (_, _) =>
		{
			UndoNotices.Shared.Measured(this, panel.ActualHeight);
			Place();
		};
		panel.KeyDown += (_, e) => NoticeFocus.OnKeyDown(e, ownKeys: false, undo, hide, close);
	}

	/// <summary>The page is shown: its notice joins the stack (if one shows), and follows the others' places.</summary>
	public void Attach()
	{
		if (!_attached)
		{
			_attached = true;
			UndoNotices.Shared.Changed += OnChanged;
		}

		Show(_notice);
	}

	/// <summary>The page is left: its notice leaves the stack (the view model keeps it, for the page shown next).</summary>
	public void Detach()
	{
		_attached = false;
		UndoNotices.Shared.Changed -= OnChanged;
		UndoNotices.Shared.Gone(this);
	}

	/// <summary>Whether the keyboard is on the notice now.</summary>
	public bool HasFocus => _panel.XamlRoot is { } root && NoticeFocus.IsWithin(FocusManager.GetFocusedElement(root) as DependencyObject, _panel);

	/// <summary>
	/// The page shows <paramref name="notice"/> (null: none). When it goes with the keyboard on it (Close, its time up) the keyboard goes back
	/// where it came from, once the page has had its say (an Undo puts it on the card that came back).
	/// </summary>
	public void Show(HomeNotice? notice)
	{
		var hadFocus = notice is null && HasFocus;
		_notice = notice;
		_hide.Visibility = notice?.CanUndo == true ? Visibility.Visible : Visibility.Collapsed; // 1.13 (clear): a failure is always said
		if (!_attached)
		{
			return;
		}

		if (notice is null)
		{
			UndoNotices.Shared.Gone(this);
			if (hadFocus)
			{
				_panel.DispatcherQueue.TryEnqueue(() =>
				{
					if (_panel.XamlRoot is { } root && (FocusManager.GetFocusedElement(root) is null || HasFocus))
					{
						NoticeFocus.Back();
					}
				});
			}

			return;
		}

		// 1.14.1 (BH-1141-m1): a silent one (its kind off) is not drawn, but its Undo is still Ctrl+Z's and X's
		UndoNotices.Shared.Show(this, notice, notice.CanUndo ? _undoAction : null,
			notice.CanUndo ? () => _undo.Visibility == Visibility.Visible && _undo.Focus(FocusState.Keyboard) : null, drawn: !notice.Silent);
		UndoNotices.Shared.Measured(this, _panel.ActualHeight);
		Place();

		// 1.22 (accessibility, HO-1): Narrator hears it as it appears, as the library's notice is heard (UndoToast), and once:
		// coming back to the page shows the same notice again without saying it again
		if (!notice.Silent && !ReferenceEquals(notice, _said))
		{
			_said = notice;
			var words = notice.Message.TrimEnd(); // "Removed Dune from Continue watching": a sentence of its own before the hint
			FluentFin.UI.Core.Live.Say(_panel, notice.CanUndo ? $"{(words.EndsWith('.') ? words : words + ".")} Undo with Control+Z." : words, "NixieUndoNotice");
		}
	}

	/// <summary>Nixie 1.14.1 (BH-1141-m1): whether a page draws <paramref name="notice"/>: not when there is none, nor a silent one (its kind off).</summary>
	public static Visibility VisibilityOf(HomeNotice? notice) => notice is null or { Silent: true } ? Visibility.Collapsed : Visibility.Visible;

	/// <summary>Nixie 1.14.1 (BH-1141-m1): the words a page shows (and Narrator reads: the text is a live region); none for a silent one.</summary>
	public static string TextOf(HomeNotice? notice) => notice is null or { Silent: true } ? "" : notice.Message;

	private void OnChanged() => _panel.DispatcherQueue.TryEnqueue(Place);

	private void Place()
	{
		var bottom = UndoNotices.Shared.BottomOf(this);
		if (Math.Abs(_panel.Margin.Bottom - bottom) > 0.5)
		{
			_panel.Margin = new Thickness(24, 0, 24, bottom);
		}
	}
}
