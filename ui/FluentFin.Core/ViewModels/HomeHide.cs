using System.Runtime.CompilerServices;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.12 (silo, B8): a Home that can hide a show from Continue watching and Next up (Silo's home dismissals). Home's view model on a
/// Silo server; never on a Jellyfin server, which has no such hide.
/// </summary>
public interface IHomeHideRow
{
	/// <summary>Whether the rows are on screen now (their page has not been left).</summary>
	bool IsShown { get; }

	/// <summary>Whether <paramref name="dto"/>'s card can hide its show: an episode's, in one of the rows, on a server that keeps the hide.</summary>
	bool CanHideShow(BaseItemDto? dto);

	/// <summary>Takes every card of <paramref name="dto"/>'s show out of both rows at once and asks the server to hide it, with an Undo.</summary>
	Task HideShow(BaseItemDto dto);
}

/// <summary>
/// Nixie 1.12 (silo, B8): which Home the card of an item record is on (Continue watching or Next up), so its menu can offer "Hide show from
/// Continue watching and Next up" (the menu is made from the card's record alone). Keyed by the record, weakly, as
/// <see cref="ContinueWatchingRows"/>: the same item's card anywhere else has its own record and no entry.
/// </summary>
public static class HomeHides
{
	private static readonly ConditionalWeakTable<BaseItemDto, WeakReference<IHomeHideRow>> s_rows = new();

	public static void Register(BaseItemDto dto, IHomeHideRow row) => s_rows.AddOrUpdate(dto, new WeakReference<IHomeHideRow>(row));

	/// <summary>The Home the card of <paramref name="dto"/> is on, while it is on screen and the card can hide its show; else null.</summary>
	public static IHomeHideRow? RowOf(BaseItemDto? dto) =>
		dto is not null && s_rows.TryGetValue(dto, out var weak) && weak.TryGetTarget(out var row) && row.IsShown && row.CanHideShow(dto) ? row : null;

	/// <summary>Whether the card's menu offers the hide.</summary>
	public static bool CanHide(BaseItemDto? dto) => RowOf(dto) is not null;

	/// <summary>The show's name in the notice ("The Twilight Zone"), or "the show".</summary>
	public static string ShowName(BaseItemDto dto) => string.IsNullOrWhiteSpace(dto.SeriesName) ? "the show" : dto.SeriesName.Trim();

	/// <summary>
	/// The notice after a hide, beside its Undo: the whole effect in plain words (the review's Major: the menu's help text said the watch
	/// service's part only on hover and to Narrator, so a click straight away never learnt it): what is hidden, where from, until when, and
	/// that a connected watch service may be told the show was dropped.
	/// </summary>
	public static string HiddenText(string show) =>
		$"{(show == "the show" ? "The show" : show)} is hidden from Continue watching and Next up until you watch it again. If a watch service is connected, Silo may tell it you dropped the show.";
}

/// <summary>
/// Nixie 1.12 (silo, B8): a show hidden from Home's two rows: the card whose menu hid it, the row's surface (Silo's dismissal is asked of that
/// surface, and its Undo too), and every card and record of the show that was taken out, with where each was, to put back on an Undo.
/// </summary>
public sealed class ShowHide(BaseItemDto dto, BaseItemViewModel? card, HomeSurface surface, Guid series, string show, Guid user = default, string server = "")
{
	/// <summary>The record of the card whose menu hid the show (Silo's dismissal names it).</summary>
	public BaseItemDto Dto { get; } = dto;

	public BaseItemViewModel? Card { get; } = card;

	public HomeSurface Surface { get; } = surface;

	public Guid Series { get; } = series;

	/// <summary>The show's name, as the notice says it.</summary>
	public string Show { get; } = show;

	/// <summary>Who hid it, on which server: an Undo after a sign-in as someone else (or elsewhere) does nothing, as a removal's.</summary>
	public Guid User { get; } = user;

	public string Server { get; } = server;

	// what was taken out, each with its place then (ascending, so putting them back in that order puts each where it was)
	internal List<(int Index, BaseItemViewModel Item)> ContinueCards { get; } = [];

	internal List<(int Index, BaseItemViewModel Item)> NextUpCards { get; } = [];

	internal List<(int Index, BaseItemDto Dto)> ContinueRecords { get; } = [];

	internal List<(int Index, BaseItemDto Dto)> NextUpRecords { get; } = [];

	/// <summary>The server's answer to the hide: true when it took it.</summary>
	internal Task<bool> Done { get; set; } = Task.FromResult(true);

	/// <summary>Undone (or put back because the server did not take it): an Undo does nothing more.</summary>
	internal bool Settled { get; set; }
}
