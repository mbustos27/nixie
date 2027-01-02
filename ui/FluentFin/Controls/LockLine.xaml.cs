using FluentFin.Core;
using FluentFin.Core.Social.Locks;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Controls;

/// <summary>Nixie 1.26 (Watch together lock): see the XAML.</summary>
public sealed partial class LockLine : UserControl
{
	public static readonly DependencyProperty DtoProperty = DependencyProperty.Register(nameof(Dto), typeof(BaseItemDto), typeof(LockLine), new PropertyMetadata(null, (d, _) => ((LockLine)d).Show()));

	private LockEntry? _entry;
	private IReadOnlyList<LockOffer> _offers = [];

	public LockLine()
	{
		InitializeComponent();
		Loaded += (_, _) =>
		{
			if (WatchLocks.App is { } locks)
			{
				locks.Changed -= OnChanged;
				locks.Changed += OnChanged;
			}

			Show();
		};
		Unloaded += (_, _) =>
		{
			if (WatchLocks.App is { } locks)
			{
				locks.Changed -= OnChanged;
			}
		};
	}

	public BaseItemDto? Dto
	{
		get => (BaseItemDto?)GetValue(DtoProperty);
		set => SetValue(DtoProperty, value);
	}

	private void OnChanged() => DispatcherQueue?.TryEnqueue(Show); // also from the inbox's thread

	private void Show()
	{
		if (App.IsClosing)
		{
			return;
		}

		_entry = Dto is { } dto ? WatchLocks.App?.Of(WatchLockActions.TitleOf(dto), dto.Id) : null;
		if (_entry is not { } entry)
		{
			Visibility = Visibility.Collapsed;
			LockState.Text = "";
			return;
		}

		var now = DateTimeOffset.UtcNow;
		_offers = WatchLockText.Offers(entry, now);
		if (entry.State == Core.Social.Locks.LockState.Locked && Dto?.UserData?.Played != true)
		{
			_offers = []; // while it is being watched the line only says so; ending is in the menu. Once all of it is seen, it is offered here
		}

		Visibility = Visibility.Visible;
		LockState.Text = WatchLocks.App!.LineOf(entry, now);
		LockButtons.Visibility = _offers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
		LockFirst.Content = _offers.Count > 0 ? _offers[0].Text : "";
		LockSecond.Content = _offers.Count > 1 ? _offers[1].Text : "";
		LockSecond.Visibility = _offers.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
	}

	private void OnFirst(object sender, RoutedEventArgs e) => Do(0);

	private void OnSecond(object sender, RoutedEventArgs e) => Do(1);

	private void Do(int which)
	{
		if (WatchLocks.App is not { } locks || _entry is not { } entry || _offers.Count <= which)
		{
			return;
		}

		var said = WatchLockActions.Do(locks, entry, _offers[which].Verb, Dto?.Id);
		Show();
		if (LockButtons.Visibility == Visibility.Collapsed || Visibility == Visibility.Collapsed)
		{
			NoticeFocus.Back(); // the button that had the keyboard is gone
		}

		if (said != LockState.Text)
		{
			ItemUserData.Say(said);
		}
	}
}
