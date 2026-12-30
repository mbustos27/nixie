using FluentFin.Core.Social;
using ReactiveUI;
using Windows.ApplicationModel.DataTransfer;

namespace FluentFin.Dialogs.Views;

/// <summary>Nixie 1.19 (social, Watch together, Beta): see the XAML. Close closes the window only; the party goes on.</summary>
public sealed partial class WatchTogetherDialog : IViewFor<WatchTogetherViewModel>
{
	private readonly Microsoft.UI.Dispatching.DispatcherQueue _queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
	private WatchTogetherViewModel? _viewModel;

	/// <summary>
	/// The dialog service hands this screen its model after it is made: the marshal onto this thread goes onto whichever model is set. 1.23: the
	/// screen makes none of its own (it made one, the service gave it a second, and the first kept its Post and Close, which hold this screen: with
	/// the app's container holding that model until exit, every opening kept the whole screen). A model replaced is let go of entirely.
	/// </summary>
	public WatchTogetherViewModel? ViewModel
	{
		get => _viewModel;
		set
		{
			if (!ReferenceEquals(_viewModel, value))
			{
				LetGo(_viewModel);
			}

			_viewModel = value;
			if (value is not null)
			{
				FluentFin.Services.LiveCount.Note(value);
				value.Post = act => _queue.TryEnqueue(() => act());
				value.Close = Hide; // 1.23: Join on a friend's invite closes the screen (the title opens behind it)
				value.PropertyChanged += OnModelChanged;
			}
		}
	}

	/// <summary>
	/// 1.23.12: an invite that went out closes the screen: the bar on every page (the chip in the player) says who is waited for and has Leave, and the
	/// person can go and pick something. One that didn't stays here with its reason. Opened again, the screen has the whole of it.
	/// </summary>
	internal static bool ClosesAfter(string? changed, bool inviting, bool active, string notice) =>
		changed == nameof(WatchTogetherViewModel.IsInviting) && !inviting && active && notice.Length == 0;

	private void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (sender is WatchTogetherViewModel model && ClosesAfter(e.PropertyName, model.IsInviting, model.IsActive, model.Notice))
		{
			_queue.TryEnqueue(Hide);
		}
	}

	/// <summary>The model holds nothing of this screen any more, and hears nothing.</summary>
	private void LetGo(WatchTogetherViewModel? model)
	{
		if (model is not null)
		{
			model.PropertyChanged -= OnModelChanged;
			model.Post = null;
			model.Close = null;
			model.Dispose();
		}
	}

	object? IViewFor.ViewModel { get => ViewModel; set => ViewModel = (WatchTogetherViewModel?)value; }

	public WatchTogetherDialog()
	{
		InitializeComponent();
		FluentFin.Services.LiveCount.Note(this);
		Closed += (_, _) => LetGo(_viewModel);
	}

	private void OnPasteCode(object sender, Microsoft.UI.Xaml.Controls.TextControlPasteEventArgs e) => FluentFin.UI.Core.CodePaste.OnPaste(sender, e);

	private void OnCopyInvite(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
	{
		if (ViewModel is not { HasInvite: true } vm)
		{
			return;
		}

		var data = new DataPackage();
		data.SetText(vm.InviteCode);
		Clipboard.SetContent(data);
		vm.Notice = "";
		FluentFin.UI.Core.Live.Say(sender as Microsoft.UI.Xaml.UIElement, "Invite copied.", "NixieWatchTogetherCopied"); // 1.22 (WT-3): the press said nothing
	}

	private void OnCopyAnswer(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
	{
		if (ViewModel is not { HasAnswer: true } vm)
		{
			return;
		}

		var data = new DataPackage();
		data.SetText(vm.AnswerCode);
		Clipboard.SetContent(data);
		vm.Notice = "";
		FluentFin.UI.Core.Live.Say(sender as Microsoft.UI.Xaml.UIElement, "Answer copied.", "NixieWatchTogetherCopied");
	}
}
