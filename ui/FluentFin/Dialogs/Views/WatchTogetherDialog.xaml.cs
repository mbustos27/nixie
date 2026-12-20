using FluentFin.Core.Social;
using ReactiveUI;
using Windows.ApplicationModel.DataTransfer;

namespace FluentFin.Dialogs.Views;

/// <summary>Nixie 1.19 (social, Watch together, Beta): see the XAML. Close closes the window only; the party goes on.</summary>
public sealed partial class WatchTogetherDialog : IViewFor<WatchTogetherViewModel>
{
	public WatchTogetherViewModel? ViewModel { get; set; } = App.GetService<WatchTogetherViewModel>();

	object? IViewFor.ViewModel { get => ViewModel; set => ViewModel = (WatchTogetherViewModel?)value; }

	public WatchTogetherDialog()
	{
		InitializeComponent();
		var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
		ViewModel!.Post = act => queue.TryEnqueue(() => act());
		Closed += (_, _) =>
		{
			ViewModel!.Post = null;
			ViewModel.Dispose();
		};
	}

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
	}
}
