using System.Reactive.Linq;
using System.Reactive.Subjects;
using FluentFin.Contracts.Services;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Xaml.Interactivity;
using ReactiveUI;
namespace FluentFin.Behaviors;

public partial class GlobalSearchBoxBehavior : Behavior<AutoSuggestBox>
{
	private IJellyfinClient _jellyfinClient = App.GetService<IJellyfinClient>();
	private IDisposable? _disposable;
	private readonly Subject<string> _textChangedSubject = new();

	// fluentfin-mpv: queries searched at once: choosing "try again" after a failed search (Seaglass 1.1.4: Enter opens the results page)
	private readonly Subject<string> _searchNow = new();

	// Seaglass 1.1.4 (review): the search is dropped (Enter, a page change, a sign-out): no list, and no late answer opening one
	private readonly Subject<System.Reactive.Unit> _drop = new();
	private ViewModels.TitleBarViewModel? _titleBar;

	protected override void OnAttached()
	{
		base.OnAttached();


		AssociatedObject.TextChanged += AssociatedObject_TextChanged;
		AssociatedObject.QuerySubmitted += AssociatedObject_QuerySubmitted;
		// Nixie 1.13 (qol #11): the empty box offers the recent searches: a click into it, or Down (the keyboard's and a gamepad's way)
		AssociatedObject.GotFocus += AssociatedObject_GotFocus;
		_keyDown ??= AssociatedObject_KeyDown;
		AssociatedObject.AddHandler(Microsoft.UI.Xaml.UIElement.KeyDownEvent, _keyDown, true);

		// fluentfin-mpv: "no results" and a failed search (with a retry) are shown instead of nothing, and a newer query's
		// answer is never replaced by an older one that came back late (SearchSuggestions)
		// Nixie 1.5 (search): the suggestions ask as the results page does (the longest word again when the whole query finds
		// nothing) and are ranked as it ranks (SearchSuggestions.For)
		_disposable = SearchSuggestions.Pipeline(_textChangedSubject, _searchNow, query => Core.Search.SearchRunner.Suggest(_jellyfinClient, query), TimeSpan.FromMilliseconds(500), _drop)
			.Subscribe(update =>
			{
				AssociatedObject.DispatcherQueue.TryEnqueue(() =>
				{
					// 1.8.1 (1.7.5's Left: Back ignored with the list open after a search, about 1 in 17): an answer to a query asked
					// before a drop (Enter, a page change) never fills the list after it (SuggestionGate)
					if (!_gate.Shows(update.IsDropped, update.Query))
					{
						return;
					}

					// 1.13 (the review, Minor 3): the drop of words emptied from the box leaves the recent searches it shows open
					if (update.IsDropped && _showingRecent)
					{
						return;
					}

					_showingRecent = false;
					AssociatedObject.ItemsSource = update.Suggestions;
					if (update.IsDropped)
					{
						AssociatedObject.IsSuggestionListOpen = false;
					}
				});
			});

		_titleBar = App.GetService<ITitleBarViewModel>() as ViewModels.TitleBarViewModel;
		if (_titleBar is not null)
		{
			_titleBar.SearchReset += OnSearchReset;
		}
	}

	/// <summary>
	/// Seaglass 1.1.4 (interaction audit, item 2): Enter, a click on a row or the search button. A row (chosen with the arrows
	/// or the mouse) acts: an item opens and the box clears, a failed search searches again, "See all" opens the results page;
	/// Enter on the text alone opens the results page for it (SearchSuggestions.OnSubmitted). Moving through the rows with the
	/// arrows only puts the row's name in the box (TextMemberPath): nothing opens until Enter.
	/// </summary>
	private void AssociatedObject_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
	{
		switch (SearchSuggestions.OnSubmitted(args.ChosenSuggestion, args.QueryText))
		{
			case SearchAction.Open open:
				KeepRecent(_typed); // 1.13 (qol #11): the words that found it
				Drop();
				sender.IsSuggestionListOpen = false;
				sender.Text = string.Empty;
				// Nixie 1.4.0 (the trail rule): an item chosen in the box's list lights the search box
				App.GetService<Core.ViewModels.TopNavigation>().ChooseSearch();
				App.Commands.DisplayDto(open.Item);
				break;
			case SearchAction.Retry retry:
				_gate.Asked(retry.Query); // 1.8.1
				_searchNow.OnNext(retry.Query);
				break;
			case SearchAction.ClearRecent:
				// 1.13 (qol #11): forgotten; the list closes, the keyboard stays in the box
				RecentSearches.Clear(_settings, _jellyfinClient.BaseUrl, _jellyfinClient.UserId);
				sender.IsSuggestionListOpen = false;
				sender.ItemsSource = null;
				_showingRecent = false;
				sender.Text = string.Empty;
				break;
			case SearchAction.ShowResults results:
				KeepRecent(results.Query); // 1.13 (qol #11)
				Drop();
				sender.IsSuggestionListOpen = false;
				SearchPageMemory.Forget(results.Query); // Nixie 1.5: a new search starts on All, its groups folded
				App.GetService<INavigationService>().NavigateTo<SearchResultsViewModel>(results.Query);
				break;
		}
	}

	// 1.8.1: which answers reach the box: those to a query asked since the last drop (each stamped as it is asked)
	private readonly SuggestionGate _gate = new();

	/// <summary>Seaglass 1.1.4 (review): the list goes, and a search still waiting or running never shows.</summary>
	private void Drop()
	{
		_gate.Dropped(); // 1.8.1
		_drop.OnNext(System.Reactive.Unit.Default);
		AssociatedObject.IsSuggestionListOpen = false;
		AssociatedObject.ItemsSource = null;
		_showingRecent = false; // 1.13 (the review, Minor 3)
	}

	private void OnSearchReset(object? sender, EventArgs e) => AssociatedObject.DispatcherQueue.TryEnqueue(Drop);

	private void AssociatedObject_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
	{
		if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
		{
			return;
		}

		// Nixie 1.13 (the review of the qol stream, Minor 3): emptied or cut below a search, the words asked are gone: an answer still due
		// for them never fills the list (the recent searches may be in it by then; SuggestionGate.Gone), and the pipeline forgets them
		// (typing them again searches again)
		if (_gate.Gone(sender.Text))
		{
			_drop.OnNext(System.Reactive.Unit.Default);
			return;
		}

		_typed = sender.Text; // 1.13 (qol #11)
		_gate.Asked(sender.Text); // 1.8.1: stamped as it is asked, on the box's thread
		_textChangedSubject.OnNext(sender.Text);
	}

	// ---- Nixie 1.13 (qol #11): recent searches ------------------------------------------------------------------------------------

	private readonly ILocalSettingsService? _settings = App.GetService<ILocalSettingsService>();

	/// <summary>The words last typed (a title opened from their suggestions keeps them as a recent search).</summary>
	private string? _typed;

	/// <summary>Whether the list holds the recent searches (not a search's answer).</summary>
	private bool _showingRecent;

	/// <summary>Down's handler, kept to take it off again.</summary>
	private Microsoft.UI.Xaml.Input.KeyEventHandler? _keyDown;

	private void KeepRecent(string? query)
	{
		try
		{
			RecentSearches.Add(_settings, _jellyfinClient.BaseUrl, _jellyfinClient.UserId, query);
		}
		catch (Exception)
		{
			// a search still runs when it can't be kept (signed out under it, the settings file busy)
		}

		_typed = null;
	}

	/// <summary>The recent searches in the empty box's list, then Clear; false when there are none (the list stays shut).</summary>
	private bool ShowRecent()
	{
		if (!string.IsNullOrEmpty(AssociatedObject.Text))
		{
			return false;
		}

		var rows = RecentSearches.Rows(RecentSearches.Read(_settings, _jellyfinClient.BaseUrl, _jellyfinClient.UserId));
		if (rows.Count == 0)
		{
			return false;
		}

		AssociatedObject.ItemsSource = rows;
		_showingRecent = true;
		AssociatedObject.IsSuggestionListOpen = true;
		return true;
	}

	// a click into the empty box (the keyboard's Y, / and Ctrl+F put it there with no list: Down opens it)
	private void AssociatedObject_GotFocus(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
	{
		if (e.OriginalSource is Microsoft.UI.Xaml.Controls.Control { FocusState: Microsoft.UI.Xaml.FocusState.Pointer })
		{
			ShowRecent();
		}
	}

	private void AssociatedObject_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
	{
		if (e.Key is Windows.System.VirtualKey.Down or Windows.System.VirtualKey.GamepadDPadDown && !AssociatedObject.IsSuggestionListOpen && ShowRecent())
		{
			e.Handled = true;
		}
	}

	protected override void OnDetaching()
	{
		_disposable?.Dispose();
		if (_titleBar is not null)
		{
			_titleBar.SearchReset -= OnSearchReset;
		}

		AssociatedObject.TextChanged -= AssociatedObject_TextChanged;
		AssociatedObject.QuerySubmitted -= AssociatedObject_QuerySubmitted;
		AssociatedObject.GotFocus -= AssociatedObject_GotFocus;
		if (_keyDown is not null)
		{
			AssociatedObject.RemoveHandler(Microsoft.UI.Xaml.UIElement.KeyDownEvent, _keyDown);
		}

		base.OnDetaching();
	}
}
