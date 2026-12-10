using CommunityToolkit.WinUI;
using FluentFin.Core;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace FluentFin.Controls;

/// <summary>Nixie 1.4.0: a library's list view row (see LibraryListRow.xaml).</summary>
public sealed partial class LibraryListRow : UserControl
{
	[GeneratedDependencyProperty]
	public partial BaseItemViewModel? Model { get; set; }

	public LibraryListRow()
	{
		InitializeComponent();
		KeyDown += Row_KeyDown;
		// Nixie 1.13 (qol #8): the row follows its title's watched state, whichever surface changed it (its own menu too)
		Loaded += (_, _) => ItemUserData.Changed += OnUserDataChanged;
		Unloaded += (_, _) => ItemUserData.Changed -= OnUserDataChanged;
	}

	partial void OnModelChanged(BaseItemViewModel? newValue)
	{
		// Nixie 1.13 (qol #8): a card's menu (Play, Mark as watched, the favorite...), as the grid's cards have: a right click, the menu
		// key, Shift+F10 or a gamepad's Menu on the row. Made again from the item as it is each time it opens (JellyfinFlyoutConverter)
		ContextFlyout = Converters.JellyfinFlyoutConverter.CardMenu(newValue?.Dto);
		Bindings.Update();
	}

	private void OnUserDataChanged(object? sender, ItemUserDataChangedEventArgs e)
	{
		if (Model is not { Dto.Id: { } id } model || id != e.ItemId)
		{
			return;
		}

		model.Dto.UserData = e.UserData;
		model.UserData = UserItemDataViewModel.FromDto(e.UserData);
		Bindings.Update();
	}

	/// <summary>"2019 · 1 h 52 min · Movie", "2008–2013 · Series".</summary>
	public static string Facts(BaseItemDto? dto)
	{
		if (dto is null)
		{
			return "";
		}

		var parts = new List<string>();
		if (dto.Type == BaseItemDto_Type.Series && Converters.BaseItemDtoConverters.SeriesYears(dto) is { Length: > 0 } years)
		{
			parts.Add(years);
		}
		else if (dto.ProductionYear is > 0 and var year)
		{
			parts.Add(year.ToString(System.Globalization.CultureInfo.InvariantCulture));
		}

		if (dto.Type != BaseItemDto_Type.Series && Converters.ItemRowConverters.Runtime(dto) is { Length: > 0 } runtime)
		{
			parts.Add(runtime);
		}

		if (!string.IsNullOrWhiteSpace(dto.OfficialRating))
		{
			parts.Add(dto.OfficialRating);
		}

		return string.Join(" · ", parts);
	}

	public static Visibility WatchedVisibility(BaseItemDto? dto) => dto?.UserData?.Played == true ? Visibility.Visible : Visibility.Collapsed;

	internal void Open()
	{
		if (Model?.Dto is { } dto)
		{
			App.Commands.DisplayDto(dto);
		}
	}

	private void Row_Tapped(object sender, TappedRoutedEventArgs e)
	{
		Open();
		e.Handled = true;
	}

	private void Row_KeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key is VirtualKey.Enter or VirtualKey.Space or VirtualKey.GamepadA && ReferenceEquals(e.OriginalSource, this))
		{
			Open();
			e.Handled = true;
		}
	}

	private void Row_PointerEntered(object sender, PointerRoutedEventArgs e) =>
		RowRoot.Background = (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"];

	private void Row_PointerExited(object sender, PointerRoutedEventArgs e) => RowRoot.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

	protected override AutomationPeer OnCreateAutomationPeer() => new LibraryListRowAutomationPeer(this);
}

internal sealed partial class LibraryListRowAutomationPeer(LibraryListRow element) : FrameworkElementAutomationPeer(element), IInvokeProvider
{
	// Nixie 1.8.1 (BH-175-M2): its element through Owner, never a field of the peer: UI Automation keeps a peer after its
	// element has left (Narrator, any assistive tool), and a peer holding the element held it and its whole tree
	private LibraryListRow Element => Owner as LibraryListRow ?? throw new Microsoft.UI.Xaml.Automation.ElementNotAvailableException();

	protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

	protected override string GetClassNameCore() => nameof(LibraryListRow);

	protected override string GetNameCore()
	{
		var name = AutomationProperties.GetName(Element);
		return string.IsNullOrEmpty(name) ? ItemLabels.CardName(Element.Model) : name;
	}

	protected override bool IsControlElementCore() => true;

	protected override bool IsContentElementCore() => true;

	protected override object GetPatternCore(PatternInterface patternInterface) =>
		patternInterface == PatternInterface.Invoke ? this : base.GetPatternCore(patternInterface);

	public void Invoke() => Element.Open();
}
