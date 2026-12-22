using System.Collections.ObjectModel;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.20.1: cards made from the library index on Silo (the Collections page's titles, a collection's own page, Home's rows, the
/// Calendar) have a poster tag but no picture address until Silo is asked: they stayed blank. The addresses are read behind the page, the
/// cards nearest its top first, and each card is drawn again where it stands. Nothing is asked on Jellyfin. 1.21.1: one of these per page
/// (or row). It knows which cards are still blank, so the page asks for the rest at its next visit (<see cref="Again"/>) when Silo was busy,
/// the hour's reads ran out, the page was left or had <see cref="MostAVisit"/> already; a title Silo has no picture for, or no longer has,
/// isn't asked again (<see cref="ISiloCardPictures.LacksPicture"/>). Call it on the page's thread; it never throws.
/// </summary>
internal sealed class SiloRowPictures(Func<IJellyfinClient?> client, Func<IEnumerable<BaseItemDto?>> shown, Action<IReadOnlySet<Guid>> drawAgain)
{
	/// <summary>The most titles one page asks for in a visit: a third of what an hour keeps for every page (<see cref="SiloIndexReads.DetailsForPages"/>).</summary>
	public const int MostAVisit = 100;

	private readonly HashSet<Guid> _blank = []; // no address known when drawn (one saved on this PC goes once FillAsync has looked)
	private CancellationTokenSource? _running;
	private int _asked;
	private bool _left;
	private bool _noted; // cards were shown since the last look at which of them this PC has saved

	/// <summary>Rows of cards: a card whose picture came is made again in its place.</summary>
	public SiloRowPictures(Func<IJellyfinClient?> client, Func<IEnumerable<ObservableCollection<BaseItemViewModel>>> rows)
		: this(client, () => rows().SelectMany(x => x).Select(x => x.Dto), came => DrawAgain(rows(), came))
	{
	}

	/// <summary>Tests: the read running, or the last one.</summary>
	internal Task Read { get; private set; } = Task.CompletedTask;

	/// <summary>The page shows new cards: a read running takes them in, in the order shown now. Once the page is left, the next visit asks.</summary>
	public void Start()
	{
		Note();
		if (!_left && _running is null)
		{
			Read = FillAsync(_running = new CancellationTokenSource());
		}
	}

	/// <summary>The page is shown again: the cards still blank are asked for (nothing when none is, or a read is running).</summary>
	public void Again()
	{
		if (_left)
		{
			(_left, _asked) = (false, 0);
		}

		Start();
	}

	/// <summary>How often the page was left: a refresh that ends after the page was left again starts nothing (<see cref="Again(int)"/>).</summary>
	public int Left { get; private set; }

	/// <summary>
	/// <see cref="Again()"/> once Back's refresh is done (it reads some of the same titles itself: asked beside it, they were read twice),
	/// unless the page was left since <see cref="Left"/> was <paramref name="left"/>.
	/// </summary>
	public void Again(int left)
	{
		if (left == Left)
		{
			Again();
		}
	}

	/// <summary>The page is left: nothing more is asked.</summary>
	public void Leave()
	{
		_left = true;
		Left++;
		_running?.Cancel();
		_running = null;
	}

	/// <summary>Remembers the cards shown now that have no picture (before a read elsewhere can bring their addresses, and they stay as drawn).</summary>
	public void Note()
	{
		if (SiloCardPicturesOf.Of(client()) is not { } pictures)
		{
			return;
		}

		var ids = new HashSet<Guid>();
		foreach (var card in shown())
		{
			if (card?.Id is { } id && ids.Add(id) && pictures.NoAddress(card))
			{
				_blank.Add(id);
			}
		}

		_blank.IntersectWith(ids);
		_noted = true;
	}

	private async Task FillAsync(CancellationTokenSource run)
	{
		try
		{
			var tried = new HashSet<Guid>();
			var waiting = new Queue<BaseItemDto>(); // the cards still blank, in the order shown
			while (_blank.Count > 0 && SiloCardPicturesOf.Of(client()) is { } pictures)
			{
				if (_noted)
				{
					// cards shown since the last look: the ones this PC has saved are drawn already (a file looked for per card, so off
					// the page's thread), the ones whose address came elsewhere are drawn again
					_noted = false;
					var cards = shown().OfType<BaseItemDto>().Where(x => x.Id is { } id && _blank.Contains(id)).DistinctBy(x => x.Id).ToList();
					var (lacking, known) = await Task.Run(() => (cards.Where(pictures.LacksPicture).ToList(), cards.Where(x => !pictures.NoAddress(x)).Select(x => x.Id!.Value).ToHashSet()));
					if (run.IsCancellationRequested)
					{
						return;
					}

					_blank.ExceptWith(cards.Select(x => x.Id!.Value).Except(lacking.Select(x => x.Id!.Value)));
					Came(known);
					waiting = new(lacking.Where(x => !tried.Contains(x.Id!.Value)));
					continue;
				}

				var next = new List<BaseItemDto>();
				while (next.Count < Math.Min(SiloIndexReads.CardDetailsPerAsk, MostAVisit - _asked) && waiting.TryDequeue(out var card))
				{
					tried.Add(card.Id!.Value);
					next.Add(card);
				}

				if (next.Count == 0)
				{
					return;
				}

				_asked += next.Count;
				await Task.Run(() => pictures.ReadPicturesAsync(next, run.Token));
				if (run.IsCancellationRequested)
				{
					return; // left: the next visit draws what came
				}

				// only this batch is looked at again, from memory: the rest of the page didn't change
				var came = next.Where(x => !pictures.NoAddress(x)).Select(x => x.Id!.Value).ToHashSet();
				Came(came);
				if (came.Count == 0)
				{
					return; // the hour's reads are used, or Silo is busy: the next visit asks
				}
			}
		}
		catch (Exception)
		{
			// left, or a failure: the cards stay as they are until the next visit
		}
		finally
		{
			if (ReferenceEquals(_running, run))
			{
				_running = null;
			}
		}
	}

	// an address came, or there is none to have: drawn again, and not asked again
	private void Came(IReadOnlySet<Guid> ids)
	{
		if (ids.Count > 0)
		{
			_blank.ExceptWith(ids);
			drawAgain(ids);
		}
	}

	/// <summary>The cards of <paramref name="rows"/> whose pictures came, made again in their places.</summary>
	public static void DrawAgain(IEnumerable<ObservableCollection<BaseItemViewModel>> rows, IReadOnlySet<Guid> came)
	{
		foreach (var row in rows)
		{
			for (var i = 0; i < row.Count; i++)
			{
				if (row[i].Dto is { Id: { } id } dto && came.Contains(id))
				{
					row[i] = BaseItemViewModel.FromDto(dto);
				}
			}
		}
	}
}
