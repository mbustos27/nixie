using FluentFin.Core.Hints;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.13 (clear, "an X and 'don't show again' on every notice kind"): Home's notice after a title left Continue watching or Up
/// next can be turned off from the notice (<see cref="NoticeKinds.HomeRemoved"/>). Off, the title still leaves and nothing is said;
/// a removal or hide that failed is still said (<see cref="SayFailed"/>). 1.14.1 (BH-1141-m1): off, its Undo still works (Ctrl+Z, the
/// gamepad's X) for the notice's usual time (<see cref="HomeNotice.Silent"/>).
/// </summary>
public partial class HomeViewModel
{
	/// <summary>Whether a removal's or a hide's notice is said (its kind not turned off on this PC).</summary>
	private bool SaysRemovals => !NoticeKinds.IsHidden(localSettings, NoticeKinds.HomeRemoved);

	/// <summary>
	/// The notice's "Don't show these again": the kind goes off, and the notice says so in its place, without its Undo (as after its X:
	/// the removal stays).
	/// </summary>
	public void HideRemovedNotices()
	{
		if (localSettings is null || Notice is not { CanUndo: true, Silent: false })
		{
			return;
		}

		NoticeKinds.Hide(localSettings, NoticeKinds.HomeRemoved);
		Notice = new HomeNotice(NoticeKinds.HiddenSaid(NoticeKinds.HomeRemoved), null);
	}
}
