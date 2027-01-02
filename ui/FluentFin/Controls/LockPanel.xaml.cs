using System.ComponentModel;
using FluentFin.Core.Social.Locks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FluentFin.Controls;

/// <summary>Nixie 1.26 (Watch together lock): see the XAML. Invite has the keyboard as it comes, and Join when the friend's invite does; the page gives it back to the video as it goes.</summary>
public sealed partial class LockPanel : UserControl
{
	private WatchLockPanel? _panel;
	private bool _joins; // Join is on the button

	public LockPanel()
	{
		InitializeComponent();
		Loaded += (_, _) => Show();
	}

	/// <summary>The panel went while its page stays.</summary>
	public Action? Closed { get; set; }

	public WatchLockPanel? Panel
	{
		get => _panel;
		set
		{
			if (ReferenceEquals(_panel, value))
			{
				return;
			}

			if (_panel is { } old)
			{
				old.PropertyChanged -= OnPanelChanged;
			}

			_panel = value;
			if (value is not null)
			{
				value.PropertyChanged += OnPanelChanged;
			}

			Show();
		}
	}

	public void NotNow() => _panel?.NotNowCommand.Execute(null);

	private void OnPanelChanged(object? sender, PropertyChangedEventArgs e) => Show();

	private void Show()
	{
		if (App.IsClosing)
		{
			return;
		}

		if (_panel is not { IsOpen: true } panel)
		{
			if (Visibility == Visibility.Visible)
			{
				Visibility = Visibility.Collapsed;
				_joins = false;
				LockLine.Text = LockDetail.Text = ""; // the next time it comes is news
				Closed?.Invoke();
			}

			return;
		}

		var comes = Visibility == Visibility.Collapsed;
		Visibility = Visibility.Visible;
		LockTitle.Text = panel.Title;
		LockPrimary.Content = panel.PrimaryText;
		if (!panel.CanPrimary && LockPrimary.FocusState != FocusState.Unfocused)
		{
			LockNotNow.Focus(LockPrimary.FocusState); // before it is disabled, or the keyboard falls off the panel
		}

		LockPrimary.IsEnabled = panel.CanPrimary;
		LockLine.Text = panel.Line;
		LockDetail.Visibility = panel.HasDetail ? Visibility.Visible : Visibility.Collapsed;
		LockDetail.Text = panel.Detail;
		var turns = panel.IsJoin && !_joins; // Invite became Join: the press that was waited for
		_joins = panel.IsJoin;
		if (comes || turns)
		{
			// once it is laid out, and after what else took the keyboard as the player stopped
			DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
			{
				if (Visibility == Visibility.Visible && !(LockPrimary.IsEnabled ? LockPrimary : LockNotNow).Focus(FocusState.Keyboard))
				{
					LockNotNow.Focus(FocusState.Keyboard);
				}
			});
		}
	}

	private void OnPrimary(object sender, RoutedEventArgs e) => _panel?.PrimaryCommand.Execute(null);

	private void OnNotNow(object sender, RoutedEventArgs e) => NotNow();
}
