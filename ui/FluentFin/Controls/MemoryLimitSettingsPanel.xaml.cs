using FluentFin.Core;
using FluentFin.Core.Settings;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Controls;

/// <summary>Nixie 1.17 (memory limiter): Settings' "Memory limit" card (MemoryLimitSettingsPanel.xaml).</summary>
public sealed partial class MemoryLimitSettingsPanel : UserControl
{
	public MemoryLimitSettingsPanel()
	{
		InitializeComponent();
	}

	public MemoryLimitSettings Memory { get; } = new(App.GetService<ISettings>());

	public IReadOnlyList<MemoryLimitChoice> Choices => MemoryBudget.Choices;

	public IReadOnlyList<MemoryLimitChoice> CacheChoices => MemoryBudget.CacheChoices;
}
