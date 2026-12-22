using FluentFin.Core.Social.Inbox;
using ReactiveUI;

namespace FluentFin.Dialogs.Views;

/// <summary>Nixie 1.21 (friend inbox): see the XAML. <see cref="DialogCommands.AddFriendAsync"/> shows it and runs the yes.</summary>
public sealed partial class AddFriendDialog : IViewFor<AddFriendViewModel>
{
	public AddFriendViewModel? ViewModel { get; set; } = App.GetService<AddFriendViewModel>();

	object? IViewFor.ViewModel { get => ViewModel; set => ViewModel = (AddFriendViewModel?)value; }

	public AddFriendDialog() => InitializeComponent();
}
