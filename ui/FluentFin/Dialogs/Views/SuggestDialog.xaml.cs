using FluentFin.Core.Social.Inbox;
using ReactiveUI;

namespace FluentFin.Dialogs.Views;

/// <summary>Nixie 1.21 (friend inbox): see the XAML. <see cref="DialogCommands"/> shows it and does what was pressed.</summary>
public sealed partial class SuggestDialog : IViewFor<SuggestViewModel>
{
	public SuggestViewModel? ViewModel { get; set; } = App.GetService<SuggestViewModel>();

	object? IViewFor.ViewModel { get => ViewModel; set => ViewModel = (SuggestViewModel?)value; }

	public SuggestDialog() => InitializeComponent();
}
