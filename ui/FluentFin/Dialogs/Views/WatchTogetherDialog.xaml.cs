using FluentFin.Core.Social;
using ReactiveUI;
using Windows.ApplicationModel.DataTransfer;

namespace FluentFin.Dialogs.Views;

/// <summary>Nixie 1.19 (social, Watch together, Beta): see the XAML. Close closes the window only; the party goes on.</summary>
public sealed partial class WatchTogetherDialog : IViewFor<WatchTogetherViewModel>
{
	private readonly Microsoft.UI.Dispatching.DispatcherQueue _queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
	private WatchTogetherViewModel? _viewModel = App.GetService<WatchTogetherViewModel>();

	/// <summary>The dialog service hands this screen its own model after it is made: the marshal onto this thread goes onto whichever model is set (not only the first).</summary>
	public WatchTogetherViewModel? ViewModel
	{
		get => _viewModel;
		set
		{
			if (!ReferenceEquals(_viewModel, value))
			{
				_viewModel?.Dispose(); // the first one, made by this screen's own initializer, is not the one shown
			}

			_viewModel = value;
			if (value is not null)
			{
				value.Post = act => _queue.TryEnqueue(() => act());
				value.Close = Hide; // 1.23: Join on a friend's invite closes the screen (the title opens behind it)
			}
		}
	}

	object? IViewFor.ViewModel { get => ViewModel; set => ViewModel = (WatchTogetherViewModel?)value; }

	public WatchTogetherDialog()
	{
		InitializeComponent();
		ViewModel!.Post = act => _queue.TryEnqueue(() => act());
		ViewModel.Close = Hide;
		Closed += (_, _) =>
		{
			ViewModel!.Post = null;
			ViewModel.Close = null;
			ViewModel.Dispose();
		};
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
