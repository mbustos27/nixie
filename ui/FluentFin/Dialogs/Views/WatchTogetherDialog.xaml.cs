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
			}
		}
	}

	/// <summary>The model holds nothing of this screen any more, and hears nothing.</summary>
	private static void LetGo(WatchTogetherViewModel? model)
	{
		if (model is not null)
		{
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
