using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace FluentFin.Core.ViewModels;

/// <summary>Nixie 1.26.1: an item page's view model: the page hears of no change once the window is gone (<see cref="WindowLife"/>), whichever answer it comes from.</summary>
public abstract class PageObject : ObservableObject
{
	protected override void OnPropertyChanged(PropertyChangedEventArgs e)
	{
		if (!WindowLife.IsGone)
		{
			base.OnPropertyChanged(e);
		}
	}
}
