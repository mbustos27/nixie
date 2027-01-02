using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Contracts.Services;
using FluentFin.Dialogs.ViewModels;
using FluentFin.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Dialogs;

public partial class DialogCommands(IContentDialogService dialogService)
{
	private bool _watchOpen;

	[RelayCommand]
	private async Task IdentifyDialog(BaseItemDto dto)
	{
		var vm = App.GetService<IdentifyViewModel>();
		await vm.Initialize(dto);

		var result = await dialogService.ShowDialog(vm, x =>
		{
			x.Closing += (_, e) =>
			{
				if (!vm.CanClose)
				{
					e.Cancel = true;
				}
			};
			x.CloseButtonClick += (_, _) => { vm.CanClose = true; };
			// Nixie 1.2.0 (admin, D65): closes on Apply only with a match picked
			x.PrimaryButtonClick += (_, _) => { vm.CanClose = vm.ViewState == IdentifyViewModelState.Result && vm.SelectedResult is not null; };
		});
	}

	[RelayCommand]
	private async Task EditMetadataDialog(BaseItemDto dto)
	{
		var vm = App.GetService<EditMetadataViewModel>();
		await vm.Initialize(dto);
		await dialogService.ShowDialog(vm, dialog => CloseOnCancelOrSaved(dialog, vm, vm.Save));
	}

	[RelayCommand]
	private async Task AddUserDialog()
	{
		var vm = App.GetService<AddUserViewModel>();
		await vm.Initialize();
		// Nixie 1.2.0 (admin, D46): closes only once the user was created (it closed on an empty form and created nothing)
		await dialogService.ShowDialog(vm, dialog => CloseOnCancelOrSaved(dialog, vm, vm.AddUser));
	}

	// Nixie 1.2.0 (admin, D81): Delete user asks in UsersViewModel.DeleteUser (DestructiveConfirm: "Delete user", Cancel the
	// default; it was an accent "Yes" as the Enter key, "Are you sure you wan to delete the user : {name}?")

	[RelayCommand]
	private async Task MediaInfoDialog(BaseItemDto dto) => await ShowBaseItemDialog<MediaInfoViewModel>(dto);

	[RelayCommand]
	private async Task EditSubtitlesDialog(BaseItemDto dto) => await ShowBaseItemDialog<EditSubtitlesViewModel>(dto);

	[RelayCommand]
	private async Task RefreshMetadataDialog(Guid id) => await ShowBaseItemDialog<RefreshMetadataViewModel>(id);


	[RelayCommand]
	private async Task EditImagesDialog(BaseItemDto dto)
	{
		var vm = App.GetService<EditImagesViewModel>();
		await vm.Initialize(dto);
		await dialogService.ShowDialog(vm, dialog => CloseOnlyOnCloseButtonClick(dialog, vm));
	}

	// Seaglass 1.1.3: no "Copy Download URL" (CopyUrlToClipboard): the URL carries the access token (api_key), and the
	// clipboard is readable by every app (Core\ItemMenu)

	[RelayCommand]
	private async Task ManageLibraryDialog(VirtualFolderInfo info) => await ManageLibrary(info);

	/// <summary>Nixie 1.2.0 (admin): the library's options; true when they were saved (the dialog closes only then).</summary>
	public async Task<bool> ManageLibrary(VirtualFolderInfo info)
	{
		var vm = App.GetService<ManageLibraryViewModel>();
		await vm.Initialize(info);
		return await dialogService.ShowDialog(vm, dialog => CloseOnCancelOrSaved(dialog, vm, vm.Save)) == ContentDialogResult.Primary;
	}

	[RelayCommand]
	private async Task CreateLibraryDialog() => await CreateLibrary();

	/// <summary>Nixie 1.2.0 (admin, D18 / D69): Add library; true when the server created it (it never could: Save returned at once).</summary>
	public async Task<bool> CreateLibrary()
	{
		var vm = App.GetService<ManageLibraryViewModel>();
		await vm.Initialize();
		return await dialogService.ShowDialog(vm, dialog => CloseOnCancelOrSaved(dialog, vm, vm.Save)) == ContentDialogResult.Primary;
	}

	[RelayCommand]
	private async Task QuickConnectAuth()
	{
		var vm = App.GetService<QuickConnectViewModel>();
		await dialogService.ShowDialog(vm, dialog => CloseOnlyOnCloseButtonClick(dialog, vm));
	}

	[RelayCommand]
	private async Task PlayOnSession(BaseItemDto dto) => await PlayOnAnotherDeviceAsync(dto);

	/// <summary>
	/// The Play On picker for <paramref name="dto"/>: true when the user picked a device and it was asked to play it there
	/// (1.2.0, the button review, P39: the legacy player's bar stops its own playback only then).
	/// </summary>
	public async Task<bool> PlayOnAnotherDeviceAsync(BaseItemDto dto)
	{
		if (await SessionPickerViewModel.IsHeldAsync(dto))
		{
			return false; // 1.26 (Watch together lock): no picker for what may not play there
		}

		var vm = App.GetService<SessionPickerViewModel>();
		await vm.Initialize(dto);
		return await dialogService.ShowDialog(vm, dialog => CloseOnlyOnCloseAndPrimaryButtonClick(dialog, vm)) == ContentDialogResult.Primary && !vm.WasHeld;
	}

	[RelayCommand]
	private async Task ChangeDefaultSession()
	{
		var vm = App.GetService<SessionPickerViewModel>();
		await vm.Initialize();
		await dialogService.ShowDialog(vm, dialog => CloseOnlyOnCloseAndPrimaryButtonClick(dialog, vm));
	}

	/// <summary>Nixie 1.19 (social, Watch together, Beta): the invite screen. Closing it leaves a party running.</summary>
	[RelayCommand]
	private Task WatchTogether() => WatchTogetherFor(null, null);

	/// <summary>1.23: the invite screen is up (a friend's invite has its Join there: the window's card stands back).</summary>
	public bool IsWatchOpen => _watchOpen;

	/// <summary>Raised on the window's thread when the invite screen opened or closed.</summary>
	public event Action? WatchOpenChanged;

	/// <summary>
	/// Nixie 1.23 (one-click invites): the invite screen, opened for a friend (their row's button: that friend is picked) or from a title (the invite
	/// names it by its shared ids, so the friend's Nixie can open it). From the player it is the title that plays.
	/// </summary>
	public async Task WatchTogetherFor(string? friendId, BaseItemDto? title)
	{
		if (_watchOpen)
		{
			return; // a held W key, or a second click: the screen is up already (two dialogs at once is an error)
		}

		_watchOpen = true;
		try
		{
			WatchOpenChanged?.Invoke();
			// made here, not taken from the app's container: the container keeps every disposable it makes until Nixie closes, so each
			// opening's view model stayed (and through it, what it held)
			var vm = App.Make<Core.Social.WatchTogetherViewModel>();
			// 1.24: a friend's title opened the player by itself: this screen isn't left over the film
			var chrome = App.GetService<Services.PlayerChrome>();
			void OnChrome(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
			{
				if (e.PropertyName == nameof(Services.PlayerChrome.IsPlayerOpen) && chrome.IsPlayerOpen)
				{
					vm.Close?.Invoke();
				}
			}

			chrome.PropertyChanged += OnChrome;
			try
			{
				vm.Prepare(friendId, TitleOf(title));
				await dialogService.ShowDialog(vm, null!);
			}
			finally
			{
				vm.Dispose(); // also when the screen could not open (another window is open: WinUI shows one at a time)
				chrome.PropertyChanged -= OnChrome; // the app's own object: it would hold this opening's model
			}
		}
		finally
		{
			_watchOpen = false;
			WatchOpenChanged?.Invoke();
		}
	}

	/// <summary>The title's shared ids, read while the screen is open; the playing title when none was given. Its name never goes anywhere.</summary>
	private static Task<Core.Social.WatchTitleRef?>? TitleOf(BaseItemDto? title)
	{
		var client = App.GetService<IJellyfinClient>();
		if (title is not null)
		{
			return Core.Social.WatchTitleRef.OfAsync(title, id => client.GetItem(id));
		}

		return Guid.TryParse(Core.Social.WatchTogetherViewModel.Playing?.Invoke(), out var playing) ? Read(playing) : null;

		async Task<Core.Social.WatchTitleRef?> Read(Guid id) => await Core.Social.WatchTitleRef.OfAsync(await client.GetItem(id), x => client.GetItem(x));
	}

	/// <summary>
	/// Nixie 1.21 (friend inbox): "Add Sam?" with the key; gives what to tell the user, null after a no. A link that asks nothing (their own, a friend's
	/// already) is only said, and so is that another window is open: WinUI shows one dialog at a time.
	/// </summary>
	public async Task<string?> AddFriendAsync(Core.Social.Inbox.AddQuestion question)
	{
		if (question.Kind != Core.Social.Inbox.AddKind.Ask)
		{
			return question.Text;
		}

		if (IsDialogOpen())
		{
			return "Close the open window first, then open the link again.";
		}

		var vm = App.GetService<Core.Social.Inbox.AddFriendViewModel>();
		vm.Question = question;
		await dialogService.ShowDialog(vm, dialog => dialog.PrimaryButtonClick += async (_, e) =>
		{
			var deferral = e.GetDeferral();
			dialog.IsPrimaryButtonEnabled = false; // one yes, however often it is pressed
			try
			{
				e.Cancel = !await vm.AddAsync();
			}
			finally
			{
				dialog.IsPrimaryButtonEnabled = true;
				deferral.Complete();
			}
		});
		return vm.Done;
	}

	/// <summary>Suggest on a friend's card: true when Send was pressed.</summary>
	public async Task<bool> SuggestTitleAsync(Core.Social.SuggestTitleViewModel vm)
	{
		if (IsDialogOpen() || App.MainWindow.Content?.XamlRoot is not { } root)
		{
			return false;
		}

		var dialog = new Views.SuggestTitleDialog(vm) { XamlRoot = root, RequestedTheme = (App.MainWindow.Content as Microsoft.UI.Xaml.FrameworkElement)?.ActualTheme ?? Microsoft.UI.Xaml.ElementTheme.Default };
		return await dialog.ShowAsync() == ContentDialogResult.Primary && vm.Picked is not null;
	}

	/// <summary>Nixie 1.21 (friend inbox): "Suggest to a friend": sent to one when the inbox has somebody to send to, else copied as in 1.19.</summary>
	[RelayCommand]
	private async Task SuggestToFriend(BaseItemDto? dto)
	{
		var player = App.GetService<PlayerChrome>();
		var wasOpen = player.IsPlayerOpen;
		if (!await Core.Services.SharedIds.ReadAsync(dto, id => App.GetService<IJellyfinClient>().GetItem(id)))
		{
			Core.ItemUserData.Say(Core.Services.SharedIds.CouldNotRead);
			return;
		}

		if (player.IsPlayerOpen && !wasOpen)
		{
			Core.ItemUserData.Say(Core.Services.SharedIds.VideoStarted);
			return;
		}

		string? note = null;
		var vm = App.GetService<Core.Social.Inbox.SuggestViewModel>();
		if (vm.Friends.Count > 0 && vm.Take(dto) && !IsDialogOpen())
		{
			var answer = await dialogService.ShowDialog(vm, null!);
			if (answer == ContentDialogResult.Primary)
			{
				Core.ItemUserData.Say(vm.Send());
			}

			if (answer != ContentDialogResult.Secondary)
			{
				return;
			}

			note = vm.Note;
		}

		Core.Social.FriendSuggest.Run(dto, App.GetService<Core.Social.SocialStore>(), text =>
		{
			var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
			data.SetText(text);
			Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
		}, note: note);
	}

	private static bool IsDialogOpen() => App.MainWindow.Content?.XamlRoot is { } root
		&& Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Any(p => p.Child is ContentDialog);

	[RelayCommand]
	private async Task SelectSyncPlayGroup()
	{
		var vm = App.GetService<SyncPlayGroupPickerViewModel>();
		await vm.Initialize();
		await dialogService.ShowDialog(vm, dialog => CloseOnAllButtonClick(dialog, vm));
	}


	// Nixie 1.2.0 (admin, D83): the library's Delete asks in LibrariesSettingsViewModel.DeleteLibrary (DestructiveConfirm:
	// "Delete library", Cancel the default; it was an accent "Yes" as the Enter key)


	private async Task ShowBaseItemDialog<TViewModel>(BaseItemDto dto)
		where TViewModel : class, IBaseItemDialogViewModel
	{
		var vm = App.GetService<TViewModel>();
		await vm.Initialize(dto);
		await dialogService.ShowDialog(vm, null!);
	}

	private async Task ShowBaseItemDialog<TViewModel>(Guid? id)
	where TViewModel : class, IItemDialogViewModel
	{
		var vm = App.GetService<TViewModel>();
		await vm.Initialize(id);
		await dialogService.ShowDialog(vm, null!);
	}

	private static void CloseOnlyOnCloseButtonClick(ContentDialog dialog, IHandleClose vm)
	{
		dialog.Closing += (_, e) =>
		{
			if (!vm.CanClose)
			{
				e.Cancel = true;
			}
		};
		dialog.CloseButtonClick += (_, _) => { vm.CanClose = true; };
	}
	private static void CloseOnlyOnCloseAndPrimaryButtonClick(ContentDialog dialog, IHandleClose vm)
	{
		dialog.Closing += (_, e) =>
		{
			if (!vm.CanClose)
			{
				e.Cancel = true;
			}
		};
		dialog.CloseButtonClick += (_, _) => { vm.CanClose = true; };
		dialog.PrimaryButtonClick += (_, _) => { vm.CanClose = true; };
	}

	/// <summary>
	/// Nixie 1.2.0 (admin): the dialog closes on Cancel, and on its primary (Save) only once <paramref name="save"/> says the
	/// server took it; otherwise it stays open with the edits, and the view model says why. Escape does not close it.
	/// </summary>
	private static void CloseOnCancelOrSaved(ContentDialog dialog, IHandleClose vm, Func<Task<bool>> save)
	{
		dialog.Closing += (_, e) =>
		{
			if (!vm.CanClose)
			{
				e.Cancel = true;
			}
		};
		dialog.CloseButtonClick += (_, _) => { vm.CanClose = true; };
		dialog.PrimaryButtonClick += async (_, e) =>
		{
			var deferral = e.GetDeferral();
			try
			{
				vm.CanClose = await save();
				e.Cancel = !vm.CanClose;
			}
			finally
			{
				deferral.Complete();
			}
		};
	}

	private static void CloseOnAllButtonClick(ContentDialog dialog, IHandleClose vm)
	{
		dialog.Closing += (_, e) =>
		{
			if (!vm.CanClose)
			{
				e.Cancel = true;
			}
		};
		dialog.CloseButtonClick += (_, _) => { vm.CanClose = true; };
		dialog.PrimaryButtonClick += (_, _) => { vm.CanClose = true; };
		dialog.SecondaryButtonClick += (_, _) => { vm.CanClose = true; };
	}
}
