using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Contracts.ViewModels;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.WhatsNew;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.ViewModels;

/// <summary>One line of the Calendar: a film, an episode, or a show's episodes of the day together (<see cref="CalendarLine"/>).</summary>
public sealed class CalendarRow
{
	internal CalendarRow(CalendarLine line)
	{
		Line = line;
		Picture = [BaseItemViewModel.FromDto(Posters.Of(line.Items[0]))];
		Note = IsMissing ? "Not in the library yet" : line.Items.All(x => x.UserData?.Played == true) ? "Watched" : "";
	}

	public CalendarLine Line { get; }

	public string Title => Line.Title;

	/// <summary>What is under the title: "S2 E4 · The Fight", "S1 E1–E8", "Film".</summary>
	public string Detail => Line.Detail.Length > 0 ? Line.Detail : "Film";

	/// <summary>The server knows of it and has no file yet.</summary>
	public bool IsMissing => Line.Items.All(x => x.LocationType == BaseItemDto_LocationType.Virtual);

	/// <summary>"Not in the library yet", "Watched", or "".</summary>
	/// <remarks>As it was drawn: a watch state changed in its titles since makes the line read again another one.</remarks>
	public string Note { get; }

	public string Spoken => string.Join(", ", new[] { Title, Detail, Note }.Where(x => x.Length > 0));

	/// <summary>Its poster's one card: a collection, as Silo's picture is read behind and the card made again (<see cref="SiloRowPictures"/>).</summary>
	public ObservableCollection<BaseItemViewModel> Picture { get; }
}

/// <summary>A day of the Calendar.</summary>
public sealed record CalendarDayRows(string Heading, IReadOnlyList<CalendarRow> Rows);

/// <summary>"Coming up" (soonest first) or "Recently released" (newest first).</summary>
public sealed record CalendarSection(string Title, IReadOnlyList<CalendarDayRows> Days);

/// <summary>
/// Nixie 1.21 (Silo, what's new: the calendar): what came out in the last two weeks and what comes in the next two months, by day, a season
/// out at once as one line. On Jellyfin the server is asked (<see cref="IJellyfinClient.GetReleases"/>). Silo's calendar has no documented read:
/// there it shows the films of the library's index on this PC, and says so.
/// </summary>
public sealed partial class CalendarViewModel(IJellyfinClient jellyfinClient, GlobalCommands commands, LibraryIndex? index = null, TimeProvider? time = null)
	: ObservableObject, INavigationAware, IKeptOnBack
{
	public const int DaysBack = 14;
	public const int DaysAhead = 60;

	/// <summary>What the page says under its title on Silo.</summary>
	public const string FilmsOnlyText = "Films only on Silo: Nixie can't read Silo's own calendar yet.";

	private readonly TimeProvider _time = time ?? TimeProvider.System;
	private CancellationTokenSource? _reading;

	public LoadState State { get; } = new("the calendar");

	[ObservableProperty]
	public partial IReadOnlyList<CalendarSection> Sections { get; private set; } = [];

	/// <summary>The line under the title.</summary>
	[ObservableProperty]
	public partial string Summary { get; private set; } = "";

	/// <summary>The line last opened: Back puts the keyboard on it again.</summary>
	public CalendarRow? Opened { get; private set; }

	private bool _pictured;

	public Task OnNavigatedTo(object parameter) => State.RunAsync(Load);

	public bool CanKeep => State.Status == LoadStatus.Empty || (State.IsLoaded && Sections.Count > 0);

	/// <summary>Back or Forward: the lines as they were; read again behind them when something may have changed, and shown only if it did.</summary>
	public async Task Returned(object parameter, bool stale)
	{
		if (stale)
		{
			await State.RefreshBehindAsync(Load);
		}
		else if (!_pictured)
		{
			_reading?.Cancel();
			await FillPictures((_reading = new CancellationTokenSource()).Token); // left before they came
		}
	}

	private async Task FillPictures(CancellationToken cancel) =>
		_pictured = await SiloRowPictures.FillAsync(jellyfinClient, [.. Sections.SelectMany(x => x.Days).SelectMany(x => x.Rows).Select(x => x.Picture)], cancel);

	public Task OnNavigatedFrom()
	{
		_reading?.Cancel();
		return Task.CompletedTask;
	}

	private async Task<LoadOutcome> Load()
	{
		_reading?.Cancel();
		var cancel = (_reading = new CancellationTokenSource()).Token;
		var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
		var silo = SessionInfo.Kind == ServerSessionKind.Silo || ServerKind.IsSilo(jellyfinClient.BaseUrl);
		Summary = silo ? FilmsOnlyText : "What came out lately and what's coming, from the libraries you use.";
		ReleasesRead? read;
		try
		{
			read = silo ? await IndexedFilms(today, cancel) is { } films ? new(films, Whole: true) : null : await jellyfinClient.GetReleases(today.AddDays(-DaysBack), today.AddDays(DaysAhead), cancel);
		}
		catch (OperationCanceledException) when (cancel.IsCancellationRequested)
		{
			return LoadOutcome.Loaded; // left
		}

		if (cancel.IsCancellationRequested)
		{
			return LoadOutcome.Loaded;
		}

		// nothing to show and a read that failed: not known, so it isn't said that nothing came out
		if (read is null || (SectionsOf(read.Items, today) is { Count: 0 } && !read.Whole))
		{
			return LoadMessages.CouldNotLoad("the calendar");
		}

		var sections = SectionsOf(read.Items, today);
		if (!Same(sections, Sections)) // the same lines stay, so the keyboard and the scroll do
		{
			Sections = sections;
			_pictured = false;
		}

		if (Sections.Count == 0)
		{
			return LoadOutcome.Empty("Nothing on the calendar", string.Create(CultureInfo.InvariantCulture,
				$"No {(silo ? "film" : "film or episode")} of the libraries came out in the last {DaysBack} days, and none is dated in the next {DaysAhead}."));
		}

		if (!_pictured)
		{
			_ = FillPictures(cancel); // Silo's; nothing to do on Jellyfin
		}

		return read.Whole ? LoadOutcome.Loaded : LoadOutcome.Partly("Some of the calendar couldn't be loaded", LoadMessages.CheckServer());
	}

	private static bool Same(IReadOnlyList<CalendarSection> a, IReadOnlyList<CalendarSection> b)
	{
		static IEnumerable<object?> All(IReadOnlyList<CalendarSection> sections) =>
			sections.SelectMany(s => s.Days.SelectMany(d => d.Rows.SelectMany(r => new object?[] { s.Title, d.Heading, r.Spoken }.Concat(r.Line.Items.Select(i => (object?)i.Id)))));
		return All(a).SequenceEqual(All(b));
	}

	/// <summary>Whether two lines are the same release: the one read again of the one opened.</summary>
	public static bool SameLine(CalendarRow a, CalendarRow b) =>
		ReferenceEquals(a, b) || a.Line.Items.Any(x => x.Id is { } id && b.Line.Items.Any(y => y.Id == id));

	/// <summary>The days as the page shows them: from today on, soonest first; then the days before it, newest first. An empty part is left out.</summary>
	internal static IReadOnlyList<CalendarSection> SectionsOf(IReadOnlyList<BaseItemDto> items, DateOnly today)
	{
		var days = ReleaseCalendar.Of(items, today, DaysBack, DaysAhead);
		static IReadOnlyList<CalendarDayRows> Shown(IEnumerable<CalendarDay> days) => [.. days.Select(x => new CalendarDayRows(x.Heading, [.. x.Lines.Select(l => new CalendarRow(l))]))];
		CalendarSection[] sections =
		[
			new("Coming up", Shown(days.Where(x => x.Date >= today))),
			new("Recently released", Shown(days.Where(x => x.Date < today).Reverse())),
		];
		return [.. sections.Where(x => x.Days.Count > 0)];
	}

	// off the page's thread: the index can be 30,000 titles
	private async Task<IReadOnlyList<BaseItemDto>?> IndexedFilms(DateOnly today, CancellationToken cancel)
	{
		if (index is null || await index.GetAsync(cancel) is not { } snapshot)
		{
			return null;
		}

		return await Task.Run(() => FilmsOf(snapshot, today), cancel);
	}

	internal static IReadOnlyList<BaseItemDto> FilmsOf(IndexSnapshot snapshot, DateOnly today)
	{
		var films = new List<BaseItemDto>();
		foreach (var entry in snapshot.Entries)
		{
			if (entry.Kind == IndexKind.Movie && DateOnly.TryParseExact(entry.PremiereDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
				&& day >= today.AddDays(-DaysBack) && day <= today.AddDays(DaysAhead))
			{
				var dto = entry.ToDto();
				dto.PremiereDate = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
				films.Add(dto);
			}
		}

		return films;
	}

	/// <summary>A line's press: a film's or an episode's page; the show's for several episodes, or for one there is no file of yet.</summary>
	[RelayCommand]
	public async Task Open(CalendarRow row)
	{
		Opened = row;
		var first = row.Line.Items[0];
		if (first is not { Type: BaseItemDto_Type.Episode, SeriesId: { } series } || (row.Line.Items.Count == 1 && !row.IsMissing))
		{
			commands.DisplayDto(first);
			return;
		}

		if (await jellyfinClient.GetItem(series) is { } show)
		{
			commands.DisplayDto(show);
			return;
		}

		ItemUserData.Say($"Couldn't open {row.Title}. {LoadMessages.CheckServer(button: false)}");
	}
}
