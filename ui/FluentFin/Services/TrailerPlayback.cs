using FluentFin.Controls;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.3.1: what every Trailer button does (the shared item hero and each theme's): a local trailer plays in the mpv
/// player like any video, a YouTube one in the theatre window (<see cref="TrailerTheater"/>). A local trailer the server cannot
/// give falls back to the remote one. Nixie 1.4.0: the button never opens the browser by itself; a trailer on another site
/// (or one the theatre can't take) shows Nixie's message with the choice to open it (<see cref="Trailers.Plan"/>), and the
/// browser opens only from that choice (<see cref="TrailerBrowser"/>).
/// </summary>
public static class TrailerPlayback
{
	/// <summary>
	/// Whether a Trailer button shows for <paramref name="dto"/>. Nixie 1.10 (B11): also for a film or show with a TMDb id when the
	/// server lists no trailer, while the lookup is offered (the switch on and a key to send: local settings only,
	/// <see cref="Core.Outside.TmdbTrailerLookup.Offered"/>). Nothing is asked of TMDb to draw it.
	/// </summary>
	public static Visibility ButtonVisibility(BaseItemDto? dto) => ButtonVisibility(dto, LookupOffered);

	/// <summary>The same with the lookup's offer given (tests: a real lookup's).</summary>
	internal static Visibility ButtonVisibility(BaseItemDto? dto, Func<bool> lookupOffered) =>
		Trailers.ShowsButton(dto, lookupOffered) ? Visibility.Visible : Visibility.Collapsed;

	private static bool LookupOffered()
	{
		try { return App.GetService<Core.Outside.TmdbTrailerLookup>().Offered; }
		catch (Exception) { return false; }
	}

	/// <summary>Plays <paramref name="dto"/>'s trailer; <paramref name="button"/> gets the keyboard back when the theatre closes.</summary>
	public static Task Play(BaseItemDto? dto, Control? button)
	{
		ILogger? log = null;
		try { log = App.GetService<ILogger<TrailerTheater>>(); }
		catch (Exception) { }

		return PlayAsync(dto, new AppStage(button, log), log);
	}

	// 1.10 trailer (B11): a press while the last one is under way with nothing on screen yet (the server's local trailer or its
	// whole item being read, no theatre up) is ignored: no stacked openings. Once the theatre is up it is modal, and the press
	// lets go (the user may close it and press again while TMDb still answers the first)
	private static int _pressing;

	/// <summary>A press's hold on <see cref="_pressing"/>, let go once (when the theatre is up, or at the end).</summary>
	private sealed class Press
	{
		private int _held = 1;

		public void LetGo()
		{
			if (Interlocked.Exchange(ref _held, 0) == 1)
			{
				Volatile.Write(ref _pressing, 0);
			}
		}
	}
	// end 1.10 trailer

	/// <summary>The Trailer button's steps, on <paramref name="stage"/> (the app's, or a test's).</summary>
	internal static async Task PlayAsync(BaseItemDto? dto, ITrailerStage stage, ILogger? log)
	{
		// 1.10 trailer (B11)
		if (Interlocked.Exchange(ref _pressing, 1) == 1)
		{
			log?.LogInformation("[trailer] a press while the last one is under way: ignored");
			return;
		}

		var press = new Press();
		// end 1.10 trailer
		try
		{
			var choice = Trailers.Choose(dto);
			if (choice.Kind == TrailerKind.Local && dto?.Id is { } id)
			{
				if (await LocalTrailer(id, stage, log) is { } local)
				{
					log?.LogInformation("[trailer] local trailer {Id} plays in the player", local.Id);
					await stage.PlayLocal(local);
					return;
				}

				log?.LogInformation("[trailer] the server gave no local trailer; the remote one, if any");
				choice = Trailers.WithoutLocal(choice);
			}

			var title = ItemMeta.HeroTitle(dto);
			// 1.10 trailer (B11): no trailer from the server (none local, none remote): Nixie looks one up on TMDb, now, on the press
			if (Trailers.LookupFor(dto, choice) is { } tmdb)
			{
				await LookUpAsync(dto!, tmdb, title, stage, log, press);
				return;
			}
			// end 1.10 trailer

			await Do(Trailers.Plan(choice, stage.HasTheater), title, stage, log);
		}
		catch (Exception ex)
		{
			log?.LogWarning(ex, "[trailer] the trailer could not be played");
		}
		finally
		{
			press.LetGo(); // 1.10 trailer
		}
	}

	private static async Task<BaseItemDto?> LocalTrailer(Guid id, ITrailerStage stage, ILogger? log)
	{
		try
		{
			return await stage.LocalTrailer(id);
		}
		catch (Exception ex)
		{
			log?.LogWarning(ex, "[trailer] the server's local trailer could not be had");
			return null;
		}
	}

	private static async Task Do(TrailerStep step, string title, ITrailerStage stage, ILogger? log)
	{
		switch (step.Kind)
		{
			case TrailerStepKind.Theater:
				stage.OpenTheater(step.VideoId!, title);
				break;
			case TrailerStepKind.Message:
				stage.ShowMessage(step.Message!, title);
				break;
			case TrailerStepKind.Dialog:
				await stage.ShowDialog(step.Message!);
				break;
			default:
				log?.LogInformation("[trailer] no trailer to play");
				break;
		}
	}

	// 1.10 trailer (B11)
	/// <summary>
	/// TMDb is asked (<see cref="ITrailerStage.LookUp"/>). An answer kept from earlier, for a page that has its whole item, plays
	/// at once. Otherwise the theatre opens at once with "Looking for a trailer" (the press visibly does something; Esc, Close
	/// and Back close it); a page drawn from a list's record then reads the whole item (the server's own trailer, if it has one,
	/// takes the screen instead), and TMDb's answer takes its place: the trailer, or Nixie's message. Closed meanwhile, the
	/// answer is shown nowhere.
	/// </summary>
	private static async Task LookUpAsync(BaseItemDto dto, Core.Outside.TmdbTitle tmdb, string title, ITrailerStage stage, ILogger? log, Press press)
	{
		var unknown = Trailers.TrailersUnknown(dto);
		Task<Core.Outside.TrailerLookupResult>? lookup = null;
		if (!unknown)
		{
			lookup = Ask(tmdb, stage, log);
			if (lookup.IsCompleted || !stage.HasTheater)
			{
				await Do(Trailers.AfterLookup(await lookup, stage.HasTheater), title, stage, log);
				return;
			}
		}

		long? ticket = null;
		if (stage.HasTheater)
		{
			ticket = stage.OpenLooking(Trailers.Looking, title);
			if (ticket is null)
			{
				log?.LogInformation("[trailer] the theatre didn't open (the player is open): nothing shown");
				return;
			}

			press.LetGo(); // the theatre is up and modal
		}

		if (unknown)
		{
			// the page's record didn't say what trailers the server lists: the whole item decides, the server's own first
			if (await WholeItem(dto.Id!.Value, stage, log) is { RemoteTrailers: not null } whole)
			{
				var choice = Trailers.Choose(whole);
				if (choice.Kind == TrailerKind.Local && whole.Id is { } id)
				{
					if (await LocalTrailer(id, stage, log) is { } local)
					{
						log?.LogInformation("[trailer] the whole item lists a local trailer: it plays in the player");
						await stage.PlayLocal(local); // the player opening closes the theatre
						return;
					}

					choice = Trailers.WithoutLocal(choice);
				}

				if (choice.Kind != TrailerKind.None)
				{
					log?.LogInformation("[trailer] the whole item lists the server's own trailer: it takes the screen");
					await Show(Trailers.Plan(choice, ticket is not null), ticket, title, stage, log);
					return;
				}
			}

			lookup = Ask(tmdb, stage, log);
		}

		await Show(Trailers.AfterLookup(await lookup!, ticket is not null), ticket, title, stage, log);
	}

	// a step in the "Looking" theatre (its ticket), or as ever when there is no theatre
	private static async Task Show(TrailerStep step, long? ticket, string title, ITrailerStage stage, ILogger? log)
	{
		if (ticket is not { } open)
		{
			await Do(step, title, stage, log);
			return;
		}

		var shown = step.Kind switch
		{
			TrailerStepKind.Theater => stage.ContinueTheater(open, step.VideoId!),
			TrailerStepKind.Message or TrailerStepKind.Dialog when step.Message is { } message => stage.ContinueMessage(open, message),
			_ => true,
		};
		if (!shown)
		{
			log?.LogInformation("[trailer] the theatre was closed before the answer came: nothing shown");
		}
	}

	// the server's whole item, null when it can't be had (TMDb is then asked with what the page has: never stuck)
	private static async Task<BaseItemDto?> WholeItem(Guid id, ITrailerStage stage, ILogger? log)
	{
		try
		{
			return await stage.WholeItem(id);
		}
		catch (Exception ex)
		{
			log?.LogWarning(ex, "[trailer] the whole item could not be read; TMDb is asked with what the page has");
			return null;
		}
	}

	// the stage's lookup, which never throws: anything unexpected is a failure in Nixie's words. An answer kept from earlier
	// (a completed task) completes this at once too: no "Looking" flash for it
	private static async Task<Core.Outside.TrailerLookupResult> Ask(Core.Outside.TmdbTitle tmdb, ITrailerStage stage, ILogger? log)
	{
		try
		{
			return await stage.LookUp(tmdb);
		}
		catch (Exception ex)
		{
			log?.LogWarning(ex, "[trailer] the TMDb lookup failed");
			return Core.Outside.TrailerLookupResult.Failed(Core.Outside.TmdbTrailerLookup.Words.Failed);
		}
	}
	// end 1.10 trailer
	/// <summary>Where the Trailer button's steps happen (the app's window; a test's stand-in). None of them opens the browser.</summary>
	internal interface ITrailerStage
	{
		/// <summary>Whether the theatre window is there.</summary>
		bool HasTheater { get; }

		/// <summary>The server's first local trailer of the item, null when it lists none.</summary>
		Task<BaseItemDto?> LocalTrailer(Guid itemId);

		/// <summary>Plays a local trailer in the player.</summary>
		Task PlayLocal(BaseItemDto trailer);

		/// <summary>Plays a YouTube trailer in the theatre.</summary>
		void OpenTheater(string videoId, string title);

		/// <summary>Shows Nixie's message in the theatre.</summary>
		void ShowMessage(TrailerMessage message, string title);

		/// <summary>No theatre: the same message and choice in a small dialog.</summary>
		Task ShowDialog(TrailerMessage message);

		// 1.10 trailer (B11)
		/// <summary>The whole item from the server (a page's record may not list its trailers), null when it isn't there.</summary>
		Task<BaseItemDto?> WholeItem(Guid itemId);

		/// <summary>Asks TMDb for the title's trailer (<see cref="Core.Outside.TmdbTrailerLookup.FindAsync"/>): only on a press.</summary>
		Task<Core.Outside.TrailerLookupResult> LookUp(Core.Outside.TmdbTitle title);

		/// <summary>Opens the theatre with <paramref name="message"/> (Looking for a trailer); its ticket, null when it didn't open.</summary>
		long? OpenLooking(TrailerMessage message, string title);

		/// <summary>The theatre of <paramref name="ticket"/>, still open, plays TMDb's trailer; false when it was closed meanwhile.</summary>
		bool ContinueTheater(long ticket, string videoId);

		/// <summary>The theatre of <paramref name="ticket"/>, still open, shows Nixie's message; false when it was closed meanwhile.</summary>
		bool ContinueMessage(long ticket, TrailerMessage message);
		// end 1.10 trailer
	}

	/// <summary>The app's stage: the window's theatre, the player, the server, a dialog.</summary>
	private sealed class AppStage(Control? button, ILogger? log) : ITrailerStage
	{
		public bool HasTheater => TrailerTheater.Current is not null;

		public async Task<BaseItemDto?> LocalTrailer(Guid itemId) =>
			(await App.GetService<IJellyfinClient>().GetLocalTrailers(itemId)).FirstOrDefault(t => t.Id is not null);

		public async Task PlayLocal(BaseItemDto trailer)
		{
			trailer.Type = BaseItemDto_Type.Trailer; // the queue plays a trailer alone (MpvQueue)
			await App.Commands.Play(trailer, null, streamsPicked: false, fromBeginning: true);
		}

		public void OpenTheater(string videoId, string title) =>
			TrailerTheater.Current?.Open(videoId, title, button, How);

		public void ShowMessage(TrailerMessage message, string title) =>
			TrailerTheater.Current?.OpenMessage(message, title, button, How);

		// 1.10 trailer (B11)
		public Task<BaseItemDto?> WholeItem(Guid itemId) => App.GetService<IJellyfinClient>().GetItem(itemId);

		public Task<Core.Outside.TrailerLookupResult> LookUp(Core.Outside.TmdbTitle title) =>
			App.GetService<Core.Outside.TmdbTrailerLookup>().FindAsync(title);

		public long? OpenLooking(TrailerMessage message, string title) =>
			TrailerTheater.Current?.OpenLooking(message, title, button, How);

		public bool ContinueTheater(long ticket, string videoId) => TrailerTheater.Current?.ContinueWithVideo(ticket, videoId) == true;

		public bool ContinueMessage(long ticket, TrailerMessage message) => TrailerTheater.Current?.ContinueWithMessage(ticket, message) == true;
		// end 1.10 trailer

		private FocusState How => button?.FocusState ?? FocusState.Programmatic;

		public async Task ShowDialog(TrailerMessage message)
		{
			log?.LogInformation("[trailer] no theatre: Nixie's message in a dialog: {Text}", message.AutomationText);
			if (button?.XamlRoot is not { } root)
			{
				return;
			}

			var dialog = new ContentDialog
			{
				Title = message.Heading,
				Content = new TextBlock { Text = message.Reason, TextWrapping = TextWrapping.Wrap },
				PrimaryButtonText = message.HasLink ? message.LinkText : "", // 1.10: no link, no choice (only Close)
				CloseButtonText = "Close",
				DefaultButton = ContentDialogButton.Close,
				XamlRoot = root,
			};
			// the button system: the choice is Secondary (never the accent), Close is the default
			if (Application.Current.Resources.TryGetValue("NixieButtonStyle", out var secondary) && secondary is Style style)
			{
				dialog.PrimaryButtonStyle = style;
			}

			if (root.Content is FrameworkElement content)
			{
				dialog.RequestedTheme = content.ActualTheme;
			}

			try
			{
				if (await dialog.ShowAsync() == ContentDialogResult.Primary)
				{
					await TrailerBrowser.Open(message.Link, $"the user picked {message.LinkText}", log);
				}
			}
			catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
			{
				// another dialog is open: nothing (and no browser)
			}
		}
	}
}
