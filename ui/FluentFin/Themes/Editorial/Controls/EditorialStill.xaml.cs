using FluentFin.Converters;
using FluentFin.Core;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FluentFin.Themes.Editorial.Controls;

/// <summary>Editorial's episode still (see EditorialStill.xaml).</summary>
public sealed partial class EditorialStill : UserControl, FluentFin.Controls.IUpNextMarked
{
	public static readonly DependencyProperty EpisodeProperty =
		DependencyProperty.Register(nameof(Episode), typeof(BaseItemDto), typeof(EditorialStill), new PropertyMetadata(null, (d, _) => ((EditorialStill)d).Apply()));

	/// <summary>The still's height over its width (the concept's 418 x 190).</summary>
	public const double Shape = 190.0 / 418.0;

	private bool _pointerOver;
	private bool _keyboardFocus;
	private int _decodedWidth;

	public EditorialStill()
	{
		InitializeComponent();
		Loaded += (_, _) =>
		{
			ItemUserData.Changed += OnUserDataChanged;
			UpdateUpNext();
			if (_decodedWidth == 0)
			{
				ApplyImage(); // back in the window without its picture asked (it left while waiting for a width)
			}
		};
		Unloaded += (_, _) =>
		{
			ItemUserData.Changed -= OnUserDataChanged;
			if (_waitingForWidth)
			{
				LayoutUpdated -= AfterLayout;
				_waitingForWidth = false;
			}
		};
		AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), false);
		GotFocus += (_, e) =>
		{
			_keyboardFocus = ReferenceEquals(e.OriginalSource, this) && FocusState is FocusState.Keyboard or FocusState.Programmatic;
			Update();
		};
		LostFocus += (_, _) => { _keyboardFocus = false; Update(); };
		RootGrid.PointerEntered += (_, _) => { _pointerOver = true; Update(); };
		RootGrid.PointerExited += (_, _) => { _pointerOver = false; Update(); };
		RootGrid.PointerCanceled += (_, _) => { _pointerOver = false; Update(); };
		RootGrid.Tapped += (_, e) =>
		{
			e.Handled = true;
			// the title opens the episode's page (as the shared episode row's does); anywhere else plays it
			if (IsIn(e.OriginalSource as DependencyObject, TitleText) && Episode is { } dto)
			{
				App.Commands.DisplayDto(dto);
				return;
			}

			Play();
		};
		ContextRequested += OnContextRequested;
		SizeChanged += (_, e) =>
		{
			var height = Math.Round(e.NewSize.Width * Shape);
			if (Math.Abs(Art.Height - height) >= 1)
			{
				Art.Height = FocusGlow.Height = height;
				FocusRing.Height = height + 8;
				FocusGlow.VerticalAlignment = VerticalAlignment.Top;
			}

			// Nixie 1.4.1: on every size change (it ignores a change under 64 px): a still waits for its width before it asks,
			// and a first width whose height rounds to the XAML's 190 changed no height, so it never asked
			ApplyImage();
		};
	}

	public BaseItemDto? Episode
	{
		get => GetValue(EpisodeProperty) as BaseItemDto;
		set => SetValue(EpisodeProperty, value);
	}

	/// <summary>Nixie 1.4.0: the episode the page's Play starts (UpNextMark).</summary>
	internal bool IsUpNext { get; private set; }

	public void UpdateUpNext()
	{
		var upNext = FluentFin.Controls.UpNextMark.IsUpNext(this, Episode?.Id);
		if (upNext != IsUpNext)
		{
			IsUpNext = upNext;
			ApplyUserData();
		}
	}

	private void Apply()
	{
		var dto = Episode;
		IsUpNext = FluentFin.Controls.UpNextMark.IsUpNext(this, dto?.Id);
		NumberText.Text = EditorialCards.StillNumber(dto);
		NumberFade.Visibility = NumberText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; // 1.23.6 (ED-4): only under a number
		TitleText.Text = dto?.Name?.Trim() ?? "";
		SynopsisText.Text = dto?.Overview?.Trim() ?? "";
		SynopsisText.Visibility = SynopsisText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
		_decodedWidth = 0;
		// Nixie 1.4.1: another episode: its picture, not the last one's (a reused still kept the season before's picture while
		// it waited for a width)
		Picture.Source = null;
		ApplyImage();
		ApplyUserData();
	}

	private bool _waitingForWidth;

	private void ApplyImage()
	{
		// Nixie 1.4.1: not before the still has its width: it asked at 450 first, then again at its drawn width (633, 873), so
		// every still of a season was downloaded twice. Without a width yet it asks after the next layout that gives it one (a
		// reused still whose size then does not change gets no SizeChanged)
		if (ActualWidth <= 0)
		{
			if (!_waitingForWidth && Episode is not null)
			{
				_waitingForWidth = true;
				LayoutUpdated += AfterLayout;
			}

			return;
		}

		var width = (int)Math.Round(Math.Max(ActualWidth, 300) * 1.5);
		if (Episode is not { } dto || Math.Abs(width - _decodedWidth) < 64)
		{
			return;
		}

		_decodedWidth = width;
		Picture.Source = ItemArtworkConverters.Thumb(dto, width);
	}

	// one layout that gives the still a width: it asks then, once (LayoutUpdated comes for every layout pass in the window)
	private void AfterLayout(object? sender, object e)
	{
		if (ActualWidth <= 0)
		{
			return;
		}

		LayoutUpdated -= AfterLayout;
		_waitingForWidth = false;
		ApplyImage();
	}

	private void ApplyUserData()
	{
		var dto = Episode;
		// Nixie 1.4.0 (the UX review's X12): the episode the season's Play starts says so first, in the title's ink and weight
		var meta = EditorialCards.StillMeta(dto);
		MetaText.Inlines.Clear();
		if (IsUpNext)
		{
			MetaText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
			{
				Text = FluentFin.Controls.UpNextMark.Label,
				FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
				Foreground = TitleText.Foreground,
			});
			if (meta.Length > 0)
			{
				MetaText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = " · " + meta });
			}
		}
		else
		{
			MetaText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = meta });
		}
		WatchedMark.Visibility = EditorialCards.Watched(dto) ? Visibility.Visible : Visibility.Collapsed;
		var progress = EditorialCards.Progress(dto);
		ProgressTrack.Visibility = progress > 0 ? Visibility.Visible : Visibility.Collapsed;
		ProgressTrack.UpdateLayout();
		ProgressFill.Width = Math.Max(4, ProgressTrack.ActualWidth * progress / 100);
		ProgressTrack.SizeChanged -= OnTrackSized;
		ProgressTrack.SizeChanged += OnTrackSized;
		if (FrameworkElementAutomationPeer.FromElement(this) is { } peer)
		{
			peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, "", ItemLabels.EpisodeRowName(dto));
		}
	}

	private void OnTrackSized(object sender, SizeChangedEventArgs e) =>
		ProgressFill.Width = Math.Max(4, e.NewSize.Width * EditorialCards.Progress(Episode) / 100);

	private void OnUserDataChanged(object? sender, ItemUserDataChangedEventArgs e)
	{
		if (Episode is not { Id: { } id } dto || id != e.ItemId)
		{
			return;
		}

		dto.UserData = e.UserData;
		ApplyUserData();
	}

	/// <summary>Enter, a click and Narrator's Invoke play the episode (as the shared episode row does).</summary>
	internal void Play()
	{
		if (Episode is { } dto)
		{
			App.Commands.PlayDtoCommand.Execute(dto);
		}
	}

	private void OnKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key is VirtualKey.Enter or VirtualKey.Space or VirtualKey.GamepadA && ReferenceEquals(e.OriginalSource, this))
		{
			if (!e.KeyStatus.WasKeyDown)
			{
				Play();
			}

			e.Handled = true;
		}
	}

	private void OnContextRequested(UIElement sender, ContextRequestedEventArgs args)
	{
		if (Episode is not { } dto || new JellyfinFlyoutConverter { IncludePlay = true }.Convert(dto, typeof(object), null!, "") is not FlyoutBase flyout)
		{
			return;
		}

		// the episode's own page, first in its menu (the keyboard's way there; a click on the title is the pointer's)
		EditorialMenus.WithPageEntry(flyout, "Episode details", dto);

		if (args.TryGetPosition(this, out var point))
		{
			flyout.ShowAt(this, new FlyoutShowOptions { Position = point });
		}
		else
		{
			flyout.ShowAt(this);
		}

		args.Handled = true;
	}

	private void Update()
	{
		FocusRing.Visibility = FocusGlow.Visibility = _keyboardFocus ? Visibility.Visible : Visibility.Collapsed;
		PlayGlyph.Opacity = _keyboardFocus || _pointerOver ? 1 : 0;
	}

	private static bool IsIn(DependencyObject? element, DependencyObject ancestor)
	{
		for (var node = element; node is not null; node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(node, ancestor))
			{
				return true;
			}
		}

		return false;
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new EditorialStillAutomationPeer(this);
}

/// <summary>Narrator reads a still as the shared episode row ("S1 E3 Sawdust, 15% watched", "3 of 8"); Invoke plays it.</summary>
internal sealed partial class EditorialStillAutomationPeer(EditorialStill element) : FrameworkElementAutomationPeer(element), IInvokeProvider
{
	// Nixie 1.8.1 (BH-175-M2): its element through Owner, never a field of the peer: UI Automation keeps a peer after its
	// element has left (Narrator, any assistive tool), and a peer holding the element held it and its whole tree
	private EditorialStill Element => Owner as EditorialStill ?? throw new Microsoft.UI.Xaml.Automation.ElementNotAvailableException();

	protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

	protected override string GetClassNameCore() => nameof(EditorialStill);

	protected override string GetNameCore()
	{
		var name = AutomationProperties.GetName(Element);
		return string.IsNullOrEmpty(name) ? FluentFin.Controls.UpNextMark.Spoken(ItemLabels.EpisodeRowName(Element.Episode), Element.IsUpNext) : name;
	}

	protected override bool IsControlElementCore() => true;

	protected override bool IsContentElementCore() => true;

	protected override IList<AutomationPeer> GetChildrenCore() => [];

	protected override object GetPatternCore(PatternInterface patternInterface) =>
		patternInterface == PatternInterface.Invoke ? this : base.GetPatternCore(patternInterface);

	public void Invoke() => Element.Play();
}
