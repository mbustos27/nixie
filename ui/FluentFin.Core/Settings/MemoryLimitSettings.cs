using CommunityToolkit.Mvvm.ComponentModel;

namespace FluentFin.Core.Settings;

/// <summary>
/// Nixie 1.17 (memory limiter): Settings' "Memory limit" card (Controls\MemoryLimitSettingsPanel). The choice is kept on this PC
/// (<see cref="SettingKeys.MemoryLimit"/>); a change reaches the tidying at once and the player's cache at the next play. The
/// detail line under the header says what the chosen limit comes to on this PC and what Nixie holds now.
/// </summary>
public sealed partial class MemoryLimitSettings(ISettings settings, Func<long>? physicalBytes = null, Func<long>? usedBytes = null) : ObservableObject
{
	private readonly Func<long> _physical = physicalBytes ?? ProcessMemory.PhysicalBytes;
	private readonly Func<long> _used = usedBytes ?? ProcessMemory.PrivateWorkingSetBytes;

	public MemoryLimitChoice Selected
	{
		get => Find(settings.MemoryLimit);
		set
		{
			if (value is not null && value.Key != Find(settings.MemoryLimit).Key)
			{
				settings.MemoryLimit = value.Key;
				OnPropertyChanged();
				OnPropertyChanged(nameof(Detail));
			}
		}
	}

	/// <summary>The chosen limit's own words, then its number and what Nixie holds now.</summary>
	public string Detail
	{
		get
		{
			var choice = Find(settings.MemoryLimit);
			var mb = MemoryBudget.BudgetMb(choice.Key, _physical());
			var limit = mb is { } n ? $"The limit on this PC is {n:N0} MB." : "There is no limit.";
			return $"{choice.Description} {limit} Nixie holds about {_used() >> 20:N0} MB now.";
		}
	}

	public MemoryLimitChoice SelectedCache
	{
		get => FindCache(settings.PlayerCache);
		set
		{
			if (value is not null && value.Key != FindCache(settings.PlayerCache).Key)
			{
				settings.PlayerCache = value.Key;
				OnPropertyChanged();
				OnPropertyChanged(nameof(CacheDetail));
			}
		}
	}

	/// <summary>The chosen video buffer's own words (applies to the next video played).</summary>
	public string CacheDetail => $"{FindCache(settings.PlayerCache).Description} Applies to the next video you play.";

	private static MemoryLimitChoice FindCache(string? key) =>
		MemoryBudget.CacheChoices.FirstOrDefault(x => x.Key == key) ?? MemoryBudget.CacheChoices[0];

	private static MemoryLimitChoice Find(string? key) =>
		MemoryBudget.Choices.FirstOrDefault(x => x.Key == key) ?? MemoryBudget.Choices[0];
}
