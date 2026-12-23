using System.Collections.ObjectModel;
using System.Reactive.Concurrency;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.WinUI.Helpers;
using FluentFin.Contracts.Services;
using FluentFin.Contracts.ViewModels;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Helpers;
using FluentFin.Services;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;

namespace FluentFin.Core.ViewModels;

public partial class SelectServerViewModel(ISettings settings,
										   [FromKeyedServices(NavigationRegions.InitialSetup)] INavigationService navigationService,
										   HomeCache homeCache,
										   IJellyfinAuthenticationService? sessions = null,
										   Microsoft.Extensions.Logging.ILogger<SiloSignInViewModel>? siloLogger = null,
										   SiloSessions? native = null) : ObservableObject, INavigationAware // 1.10 (silo, B0): the kept native sessions (null: tests)
{
	private int _found;

	/// <summary>
	/// 1.9.1 (silo, step 2a): the sign-in for an address that is a Silo server's own (shown in place of the address box). 1.11 (silo, S1): it
	/// is a native sign-in, the app's session (<see cref="IJellyfinAuthenticationService.SignInToSilo"/>), with nothing asked of Silo's
	/// Jellyfin-compatible layer.
	/// </summary>
	public SiloSignInViewModel Silo { get; } = new(sessions!, siloLogger);

	/// <summary>
	/// 1.9.1 (silo): whether an address that did not answer as Jellyfin is Silo's own (one GET of /api/v2/system/info; a seam for tests).
	/// 1.11 (silo, S1): its outcome is one line of the log. Null (the app): the real check, which also says where a same-host redirect led.
	/// </summary>
	internal Func<string, CancellationToken, Task<bool>>? SiloDetect { get; set; }

	// the review of b2: where the Silo check found Silo (its one same-host redirect's address, else the typed one): the sign-in opens
	// there; null when it isn't Silo's
	private async Task<string?> DetectSilo(string url, CancellationToken ct)
	{
		if (SiloDetect is { } seam)
		{
			return await seam(url, ct) ? url : null;
		}

		return await SiloSignInViewModel.DetectAt(url, ct, siloLogger);
	}

	/// <summary>
	/// The review of b2 (Minor 4): the page's own cancellation: leaving it ends the checks under way, so a late answer never opens a sign-in
	/// on a page the user left.
	/// </summary>
	private CancellationTokenSource _page = new();

	/// <summary>
	/// 1.11 (silo, S1; the owner's b1 test): the Silo check's own time, after the address's own answer (the 10 s of
	/// <see cref="ConnectTimeout"/> could be used up before it began).
	/// </summary>
	internal TimeSpan DetectTimeout { get; set; } = TimeSpan.FromSeconds(8);

	/// <summary>1.11 (silo, S1): the Silo check ran out of time on a page that isn't clearly Silo's: a plain retry.</summary>
	public const string SiloTimedOut = "Silo didn't answer in time. Try again.";

	[ObservableProperty]
	public partial bool HasServers { get; set; } = settings.Servers.Count > 0;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsBusy))]
	public partial bool IsDetecting { get; set; }

	/// <summary>fluentfin-mpv: an address is being checked (docs/research/ux-review.md F2): Next shows progress, inputs wait.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsBusy), nameof(IsIdle))]
	public partial bool IsConnecting { get; set; }

	/// <summary>fluentfin-mpv: what is going on, under the buttons ("Connecting to …", "Looking for servers on this network…").</summary>
	[ObservableProperty]
	public partial string StatusText { get; set; } = "";

	/// <summary>fluentfin-mpv: why the last attempt did not work and what to do, shown on the page instead of in a dialog.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasError))]
	public partial string ErrorMessage { get; set; } = "";

	public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

	public bool IsBusy => IsConnecting || IsDetecting;

	public bool IsIdle => !IsConnecting;

	public ObservableCollection<SavedServer> Servers => settings.Servers;

	/// <summary>fluentfin-mpv: how long an address may take to answer before the page gives up on it and says why.</summary>
	internal TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(10);

	/// <summary>fluentfin-mpv: the server's public info (a seam for tests).</summary>
	internal Func<string, CancellationToken, Task<(PublicSystemInfo? Info, string? Error)>> PublicInfo { get; set; } = JellyfinAuthenticationService.GetPublicInfo;

	/// <summary>fluentfin-mpv: the LAN discovery broadcast (a seam for tests).</summary>
	internal Func<Action<DiscoveryInfo>, Action, Task> Discover { get; set; } = ServerDiscovery.DiscoverServersAsync;

	/// <summary>fluentfin-mpv: the networks this PC is on, remembered with a local address (a seam for tests).</summary>
	internal Func<IReadOnlyList<string>> NetworkNames { get; set; } = () => [.. NetworkHelper.Instance.ConnectionInformation.NetworkNames];

	/// <summary>1.22: the time (a seam for tests): the yes to "sign in anyway" is never the second half of a double click.</summary>
	internal Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

	/// <summary>1.22: how long after the question a second press counts as the yes.</summary>
	internal static readonly TimeSpan AskPause = TimeSpan.FromSeconds(1);

	private (string Key, Core.NetworkFacts At, DateTimeOffset When)? _askedFor;

	private static Core.NetworkFacts NetworkNow() => SavedServerExtensions.NetworkNow();

	/// <summary>
	/// 1.22 (S3, S4): a saved server's row, when its sign-in would go to an unencrypted home-network address on a network that
	/// isn't the one it was saved on: the first press asks (true: nothing more happens), the second (not a double click's) is
	/// the yes, for this network and this run. Any other row, a typed address or leaving the page drops the question.
	/// </summary>
	private bool AsksFirst(SavedServer server) => AsksFirst(server, out _);

	/// <param name="keptYes">
	/// The yes was just given for a kept Silo session of a server with no Silo address of its own (<see cref="KeptAway"/>),
	/// and it is the sign-in the row stands for: the row goes on with it. Null otherwise.
	/// </param>
	private bool AsksFirst(SavedServer server, out SavedUser? keptYes)
	{
		keptYes = null;
		var now = NetworkNow();
		var choice = server.SignInChoice(now);
		var key = server.AddressKey();
		// 1.22: a server with no Silo address of its own whose saved sign-in is a kept Silo session: the question is about the
		// address that session goes to. Its row judged only the server's own address and never asked, so the held sign-in
		// had no way to a yes
		var kept = choice.AskFirst || Core.ServerAddressChoice.Allowed(key, now) ? null : KeptAway(server, now);
		if (!choice.AskFirst && kept is null)
		{
			_askedFor = null;
			return false;
		}

		if (_askedFor is { } asked && asked.Key == key && Core.ServerAddressChoice.Same(asked.At, now))
		{
			if (Clock() - asked.When < AskPause)
			{
				return true; // a double click: still the question
			}

			_askedFor = null;
			ErrorMessage = "";
			Core.ServerAddressChoice.Allow(key, now);
			keptYes = kept is { } held && SavedSignIns.SameUserName(held.User.Username, SavedSignIns.UsernameFor(server)) ? held.User : null;
			return false;
		}

		_askedFor = (key, now, Clock());
		// after the question, on a network with no name of its own: why it is asked each time there
		var after = Core.ServerAddressChoice.CanRemember(now) ? "" : Core.ServerAddressChoice.AskEachTime(now);
		ErrorMessage = Core.ServerAddressChoice.AskWords(LoginViewModel.ServerNameOf(server), kept?.Url ?? choice.Url) + after;
		ShowOffer();
		return true;
	}

	/// <summary>
	/// 1.22: a saved server with no Silo address of its own that keeps a native Silo sign-in (its Silo address was dropped
	/// when a Jellyfin address was typed for it): the kept session, and the address it goes to, when that address may be
	/// another device on this network (<see cref="SavedServerExtensions.SecretIsAwayAt"/>; the person's yes is not counted
	/// here). The sign-in the row stands for comes first. Read on this PC: nothing is asked of any address. Null: none.
	/// </summary>
	private (SavedUser User, string Url)? KeptAway(SavedServer server, Core.NetworkFacts now)
	{
		if (native is null || !string.IsNullOrWhiteSpace(server.SiloUrl))
		{
			return null;
		}

		var first = SavedSignIns.UsernameFor(server);
		foreach (var user in server.Users.Where(x => x.Kind == ServerSessionKind.Silo && x.Silo.Length > 0).OrderByDescending(x => SavedSignIns.SameUserName(x.Username, first)).ToList())
		{
			if (native.ReadSaved(user)?.SiloUrl.Trim().TrimEnd('/') is { Length: > 0 } url && server.SecretIsAwayAt(url, now))
			{
				return (user, url);
			}
		}

		return null;
	}

	// ---- 1.22 (the review's M2): the offer to stop asking on this network. NEEDS THE OWNER'S LOOK: its place and words

	/// <summary>The offer's line ("" when there is none): a server whose last sign-in chosen on this network worked.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasRememberOffer))]
	public partial string RememberOffer { get; set; } = "";

	public bool HasRememberOffer => RememberOffer.Length > 0;

	public string RememberButton => Core.ServerAddressChoice.RememberButton;

	private SavedServer? _offered;

	/// <summary>Shows the offer for the first saved server that has one on this network (the page opening, a question asked).</summary>
	internal void ShowOffer()
	{
		var now = NetworkNow();
		_offered = Servers.FirstOrDefault(s => s.OffersToRemember(now, KeptAway(s, now)?.Url) && !Core.ServerAddressChoice.OfferClosed(s.AddressKey(), now)); // (one closed stays closed for this run)
		// (the address named is the one the sign-in goes to: a kept Silo session's own, when the server's own isn't asked about)
		RememberOffer = _offered is { } server
			? Core.ServerAddressChoice.RememberOffer(LoginViewModel.ServerNameOf(server), (server.SignInIsAway(now) ? null : KeptAway(server, now)?.Url) ?? server.SignInChoice(now).Url)
			: "";
	}

	/// <summary>The offer's button: this network is remembered for that server. Nothing signs in: the row does, without a question now.</summary>
	[RelayCommand]
	private void RememberNetwork()
	{
		var now = NetworkNow();
		if (_offered is not { } server || !server.OffersToRemember(now, KeptAway(server, now)?.Url) || !server.TrustNetwork(now))
		{
			ShowOffer(); // the network changed meanwhile: nothing is remembered
			return;
		}

		settings.SaveServerDetails();
		_askedFor = null;
		_offered = null;
		RememberOffer = "";
		ErrorMessage = Core.ServerAddressChoice.Remembered(LoginViewModel.ServerNameOf(server));
	}

	/// <summary>
	/// The offer's close button: neither yes nor no. Nothing is remembered and nothing is forgotten; the offer for this
	/// server on this network isn't shown again in this run (another server's still is).
	/// </summary>
	[RelayCommand]
	private void CloseOffer()
	{
		if (_offered is { } server)
		{
			Core.ServerAddressChoice.CloseOffer(server.AddressKey(), NetworkNow());
		}

		ShowOffer();
	}

	/// <summary>The undo's words in a saved server's menu.</summary>
	public static string AskAgainText => Core.ServerAddressChoice.AskAgainButton;

	/// <summary>Whether a saved server's menu shows the undo: a network is remembered for it.</summary>
	public static bool CanAskAgain(SavedServer? server) => server is { TrustedNetworks.Count: > 0 } || JellyseerrRemembered(server) is not null;

	// the Jellyseerr address set up for the server, when a network is remembered for it (Requests signs in there by itself)
	private static string? JellyseerrRemembered(SavedServer? server) =>
		server is not null && FluentFin.Plugins.Jellyseer.JellyseerOptions.Current is { } options
		&& options.ServerMapping.TryGetValue(server.Id, out var url) && options.RememberedNetworks.ContainsKey(Core.JellyseerrAsk.Normal(url))
			? url
			: null;

	/// <summary>
	/// 1.22: the undo of "Remember this network", in a saved server's menu: every network remembered for it is forgotten
	/// (and the one noted for an offer, and this run's yes), so the next sign-in away from the network its address was saved
	/// on asks first. Nothing else changes: the server, its saved sign-ins and its own network stay, and nothing signs in.
	/// </summary>
	[RelayCommand]
	private void AskAgain(SavedServer? server)
	{
		if (server is null || !Servers.Contains(server) || !CanAskAgain(server))
		{
			return;
		}

		// and the networks remembered for its Jellyseerr address: Requests asks before signing in there again
		if (JellyseerrRemembered(server) is { } requests && FluentFin.Plugins.Jellyseer.JellyseerOptions.Current is { } options && Core.JellyseerrAsk.Forget(requests, options.RememberedNetworks))
		{
			options.Save?.Invoke();
		}

		server.TrustedNetworks.Clear();
		server.ChosenNetwork = [];
		Core.ServerAddressChoice.Forget(server.AddressKey());
		settings.SaveServerDetails();
		_askedFor = null;
		ShowOffer();
		ErrorMessage = Core.ServerAddressChoice.AskAgainDone(LoginViewModel.ServerNameOf(server));
	}

	/// <summary>
	/// 174-signin: the line the page opens with (<see cref="SetupNotice"/>: a saved sign-in the server refused at the start,
	/// one Sign out couldn't remove), in the page's warning, where the page says what went wrong.
	/// </summary>
	public Task OnNavigatedTo(object parameter)
	{
		if (parameter is SetupNotice { SiloSignIn: true, Server: { SiloUrl.Length: > 0 } server } silo)
		{
			// 1.11 (silo, S1): a Silo server's sign-in is Silo's own (asked once for a 1.10 sign-in through its layer, a session Silo ended,
			// Switch user): the panel opens at its Silo address, with the name and the line
			// 1.22 (the audit, row 13): not at an unencrypted home address on another network before the person's yes: Silo's
			// form would send the typed password there. The list stays, with the question; the row's next press is the yes
			_askedFor = null;
			if (!AsksFirst(server))
			{
				OpenSilo(server, silo.Username, silo.Message.Length > 0 ? silo.Message : null);
				return Task.CompletedTask;
			}
		}
		else if (parameter is SetupNotice notice)
		{
			ErrorMessage = notice.Message;
		}

		foreach (var saved in Servers)
		{
			Core.ServerAddressChoice.ForgetTyped(saved.AddressKey()); // 1.22: a sign-in at a typed address that was left: the address is dropped
		}

		ShowOffer(); // 1.22: a network the person signed in on by choice before

		return Task.CompletedTask;
	}

	/// <summary>1.11 (silo, S1): Silo's own sign-in for a saved Silo server (its Silo address), with a name and a line.</summary>
	private void OpenSilo(SavedServer server, string? username, string? message)
	{
		ErrorMessage = "";
		Silo.BuildServer = BuildSiloServer;
		Silo.CommitServer = CommitSiloServer;
		Silo.Begin(server.SiloUrl, username, message);
	}

	/// <summary>
	/// A saved server's row: 1.11 (silo, S1): a Silo server (one with a Silo address) goes on with its saved native sign-in (a 1.10 one
	/// through its layer becomes native), as the start does, else opens Silo's own sign-in, with the name; any other server as before
	/// (checked, then its sign-in page).
	/// </summary>
	[RelayCommand]
	private async Task OpenSavedServer(SavedServer server)
	{
		if (IsConnecting)
		{
			return;
		}

		Core.ServerAddressChoice.ForgetTyped(server.AddressKey()); // the row is the saved address, whatever was typed for it before
		if (AsksFirst(server, out var keptYes))
		{
			return;
		}

		// (1.22: the yes just given for a kept Silo session of a server with no Silo address: the row goes on with that
		// session, as the start would have; on its own network the row opens the server's sign-in page, as it always did)
		if (string.IsNullOrWhiteSpace(server.SiloUrl) && keptYes is null)
		{
			await Connect(server.GetAddressChoice(NetworkNow()).Url, typed: false);
			return;
		}

		var name = SavedSignIns.UsernameFor(server);
		string? message = null;
		if (sessions is not null && (keptYes ?? SavedSignIns.Saved(server, name)) is { } saved)
		{
			ErrorMessage = "";
			IsConnecting = true;
			StatusText = $"Signing in to {LoginViewModel.ServerNameOf(server)}…";
			bool signedIn;
			try
			{
				using var bound = new CancellationTokenSource(ConnectTimeout);
				signedIn = await sessions.Authenticate(server, saved, bound.Token);
			}
			catch (Exception ex)
			{
				Serilog.Log.Warning(ex, "A saved Silo sign-in from the server list failed");
				signedIn = false;
			}
			finally
			{
				IsConnecting = false;
				StatusText = "";
			}

			if (signedIn)
			{
				navigationService.NavigateTo<ShellViewModel>();
				return;
			}

			if (keptYes is not null)
			{
				// (the review's Major 1: the yes was for this try, and it failed. Kept, the next press found nothing to ask about
				// and opened the server's other address instead: the kept session had no way back in this run. The next press asks
				// again, and its yes tries again)
				Core.ServerAddressChoice.Forget(server.AddressKey());
			}

			message = sessions.SavedSignInProblem;
			if (!sessions.NativeSignInNeeded)
			{
				ErrorMessage = message ?? $"Couldn't sign in to {LoginViewModel.ServerNameOf(server)}. Try again; if it keeps happening, the app's log has the details.";
				return; // kept for the next try (the network, a pause): no sign-in is asked for
			}
		}

		if (string.IsNullOrWhiteSpace(server.SiloUrl))
		{
			// (the kept session ended, and the server has no Silo address to open Silo's sign-in at: its own sign-in page)
			await Connect(server.GetAddressChoice(NetworkNow()).Url, typed: false);
			return;
		}

		OpenSilo(server, name, message);
	}

	/// <summary>1.9.1 (silo): leaving the page ends a Silo sign-in that is under way (its code withdrawn, its native session ended): it never opens the shell from a page the user left.</summary>
	public Task OnNavigatedFrom()
	{
		_page.Cancel(); // the review of b2: the checks under way end with the page
		_askedFor = null; // 1.22: a question left unanswered is not answered by a press after coming back
		return Silo.LeaveAsync();
	}

	/// <summary>fluentfin-mpv: the first time (no saved server) the page looks for servers on this network by itself.</summary>
	public Task OnShown() => HasServers || IsDetecting ? Task.CompletedTask : DetectServers();

	[RelayCommand]
	private async Task DetectServers()
	{
		if (IsDetecting)
		{
			return;
		}

		ErrorMessage = "";
		IsDetecting = true;
		if (!IsConnecting)
		{
			StatusText = "Looking for servers on this network…";
		}

		Interlocked.Exchange(ref _found, 0);
		var done = new TaskCompletionSource();
		void Finish(string? error)
		{
			IsDetecting = false;
			if (!IsConnecting)
			{
				StatusText = "";
			}

			// fluentfin-mpv: a search that found nothing says so, and what to do instead
			if (!IsConnecting && (error is not null || Volatile.Read(ref _found) == 0))
			{
				ErrorMessage = error ?? "No Jellyfin server answered on this network. Enter its address above, for example https://jellyfin.example.com:8920.";
			}

			done.TrySetResult();
		}

		try
		{
			await Discover(ServerDiscovered, () => RxSchedulers.MainThreadScheduler.Schedule(() => Finish(null)));
		}
		catch (Exception ex)
		{
			// no network, or broadcasts refused: the button must not spin for ever
			// 1.1.4 (states; layout audit #11): the exception's words go to the log, not onto the page
			Serilog.Log.Warning(ex, "Looking for servers on this network failed");
			Finish("Couldn't look for servers on this network (it may be blocked by a firewall or a VPN). Enter the server's address above instead.");
		}

		await done.Task;
	}

	[RelayCommand]
	private Task CheckConnectivityAndGoToLogin(string url)
	{
		_askedFor = null; // (1.22: an address typed or picked instead of the row that asked)
		return Connect(url, typed: true);
	}

	/// <param name="typed">The person typed or picked this address (false: a saved server's row, its saved address).</param>
	private async Task Connect(string url, bool typed)
	{
		if (IsConnecting)
		{
			return;
		}

		url = url?.Trim() ?? "";
		if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https"))
		{
			ErrorMessage = string.IsNullOrEmpty(url)
				? "Enter the server's address, for example https://jellyfin.example.com:8920."
				: $"“{url}” is not a full address. Start it with http:// or https://, for example https://jellyfin.example.com:8920.";
			return;
		}

		ErrorMessage = "";

		// 1.11 (silo, S1; the owner's b1 test): a saved Silo server's own address, typed: straight to that server, as its row does, with no
		// check of the address. 1.11.1: unless Silo's own id there (system/identity) names another server than the saved one: then it is a
		// new server, and the page says so
		if (Servers.Where(x => SameAddress(x.SiloUrl, url)).ToList() is { Count: > 0 } savedAt)
		{
			var (open, other) = await SavedSiloAtAsync(url, address, savedAt);
			if (open is not null)
			{
				if (typed && open.SignInIsAway())
				{
					// 1.22: the person typed this address here: that is the yes, for this network and this run. Nothing is
					// remembered by it (the security review's Major 2: it was, for good, before any sign-in, also when the
					// server's own id couldn't be read: a typo or a device at that address made this network a trusted one).
					// After a sign-in that works, the server list offers to remember the network
					Core.ServerAddressChoice.Allow(open.AddressKey(), NetworkNow());
				}

				await OpenSavedServer(open);
			}
			else if (other is not null)
			{
				Silo.BuildServer = BuildSiloServer;
				Silo.CommitServer = CommitSiloServer;
				Silo.Begin(url, null, AnotherServerAt(LoginViewModel.ServerNameOf(other)));
			}

			return;
		}

		if (_page.IsCancellationRequested)
		{
			_page = new CancellationTokenSource(); // the page is shown again
		}

		var page = _page.Token;
		IsConnecting = true;
		StatusText = $"Connecting to {address.Authority}…";
		PublicSystemInfo? info = null;
		string? error = null;
		var silo = false;
		string? siloAt = null;
		try
		{
			var note = new JellyfinAuthenticationService.PublicInfoNote();
			var slow = false;
			using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(page))
			{
				timeout.CancelAfter(ConnectTimeout);
				JellyfinAuthenticationService.Noting.Value = note;
				try
				{
					(info, error) = await PublicInfo(url, timeout.Token);
				}
				catch (OperationCanceledException) when (page.IsCancellationRequested)
				{
					return; // the page was left
				}
				finally
				{
					JellyfinAuthenticationService.Noting.Value = null;
				}

				slow = timeout.IsCancellationRequested; // the address ran out of time: not asked again
			}

			if (note.SettledUrl is { Length: > 0 } settledUrl)
			{
				// the first update after 1.21.1 (redirects): the typed http address sends on to https on the same host: that is the
				// address saved and signed in at (no password goes to the http one)
				url = settledUrl;
			}

			if (page.IsCancellationRequested)
			{
				return; // the page was left: nothing opens on it
			}

			if (info is null && note.SiloPage)
			{
				// 1.11 (silo, S1; the owner's b1 test): the page is clearly Silo's: its own sign-in opens, whatever system/info does (the
				// sign-in checks the contract itself and says what's wrong)
				silo = true;
			}
			else if (info is null && !note.SkipSilo && !slow)
			{
				// 1.9.1 (silo): an address that is not a Jellyfin server may be a Silo server's own (the web app's address): one more
				// request, only here (a user-started add), and not when the first one was slow or pausing. A Jellyfin answers 404 there.
				// 1.11 (silo, S1): with its own time (the first answer could use up the page's 10 s), its outcome logged
				using var detecting = CancellationTokenSource.CreateLinkedTokenSource(page);
				detecting.CancelAfter(DetectTimeout);
				try
				{
					siloAt = await DetectSilo(url, detecting.Token);
					silo = siloAt is not null;
				}
				catch (OperationCanceledException) when (detecting.IsCancellationRequested)
				{
					silo = false;
				}

				if (page.IsCancellationRequested)
				{
					return; // the page was left: nothing opens on it
				}

				if (!silo && detecting.IsCancellationRequested && note.WebPage)
				{
					// the review of b2 (Minor 3): only after a web page (nothing said it isn't Silo); any other first answer keeps its words
					error = SiloTimedOut;
				}
			}
		}
		finally
		{
			IsConnecting = false;
			StatusText = "";
		}

		if (silo)
		{
			Silo.BuildServer = BuildSiloServer;
			Silo.CommitServer = CommitSiloServer;
			Silo.Begin(siloAt ?? url); // the review of b2: where the check found Silo (a same-host redirect: https)
			return;
		}

		if (info is null)
		{
			ErrorMessage = error ?? $"No Jellyfin server answered at {url}. Check the address and port, then try again.";
			return;
		}

		var server = RememberServer(url, info, typed);

		navigationService.NavigateTo<LoginViewModel>(server);
	}

	// ---- 1.11.1: a saved Silo address that now leads to another server

	/// <summary>1.11.1: Silo's own id at an address (<c>system/identity</c>, public; a seam for tests). Null (the app): the real read.</summary>
	internal Func<string, CancellationToken, Task<string?>>? SiloIdentity { get; set; }

	/// <summary>1.11.1: how long the typed saved Silo address's id may take; past it, the saved server opens as before.</summary>
	internal TimeSpan IdentityTimeout { get; set; } = TimeSpan.FromSeconds(5);

	/// <summary>1.11.1: the words when a saved Silo server's address now leads to another server: it is added as a new one.</summary>
	public static string AnotherServerAt(string savedName) =>
		$"This address now leads to a different server from the saved “{savedName}”. Sign in to add it as a new server; “{savedName}” stays in the list until you remove it.";

	/// <summary>
	/// 1.11.1: which saved server a typed Silo address (<paramref name="savedAt"/>: the saved servers with that Silo address) opens, by Silo's
	/// own id there: the one it names (Open); one this PC can't tell (no id kept), as before (Open); else none (Other: the first saved one,
	/// for the words). An id that can't be read in <see cref="IdentityTimeout"/> opens the first saved one, as before. Both null: the page
	/// was left.
	/// </summary>
	private async Task<(SavedServer? Open, SavedServer? Other)> SavedSiloAtAsync(string url, Uri address, List<SavedServer> savedAt)
	{
		if (_page.IsCancellationRequested)
		{
			_page = new CancellationTokenSource(); // the page is shown again
		}

		var page = _page.Token;
		string? id = null;
		IsConnecting = true;
		StatusText = $"Connecting to {address.Authority}…";
		try
		{
			using var bound = CancellationTokenSource.CreateLinkedTokenSource(page);
			bound.CancelAfter(IdentityTimeout);
			id = await (SiloIdentity ?? SiloSignInViewModel.IdentityAt)(url, bound.Token);
		}
		catch (Exception ex) when (ex is SiloException or HttpRequestException or OperationCanceledException or InvalidOperationException or IOException)
		{
			Serilog.Log.Information("A saved Silo server's address was typed; its id couldn't be read ({Error}): the saved server opens", ex.GetType().Name);
		}
		finally
		{
			IsConnecting = false;
			StatusText = "";
		}

		if (page.IsCancellationRequested)
		{
			return (null, null);
		}

		if (id is null)
		{
			return (savedAt[0], null);
		}

		if ((savedAt.FirstOrDefault(x => NativeIdsOf(x).Contains(id)) ?? savedAt.FirstOrDefault(x => NativeIdsOf(x).Count == 0)) is { } same)
		{
			return (same, null);
		}

		Serilog.Log.Information("A saved Silo server's address was typed, and it now leads to another server (its id differs): added as a new one");
		return (null, savedAt[0]);
	}

	/// <summary>
	/// 1.11.1: Silo's own ids this PC knows for a saved server: the id each kept native session read from <c>system/identity</c>
	/// (<see cref="SiloKept.ServerId"/>). Never the row's own id (the review's Minor 2): a row added in 1.10 through Silo's layer has the layer's
	/// id, at the same address too, and taking it for Silo's said "a different server" and added a second row at every native sign-in. Empty:
	/// can't tell.
	/// </summary>
	private HashSet<string> NativeIdsOf(SavedServer server)
	{
		var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (native is not null)
		{
			foreach (var user in server.Users.Where(x => x.Silo.Length > 0))
			{
				if (native.ReadSaved(user)?.ServerId is { Length: > 0 } kept)
				{
					ids.Add(kept);
				}
			}
		}

		return ids;
	}

	// 1.11.1: a saved server this PC knows to be another server than Silo's own id here says (never one it can't tell)
	private bool IsAnotherServer(SavedServer server, string? serverId) =>
		serverId is { Length: > 0 } && NativeIdsOf(server) is { Count: > 0 } ids && !ids.Contains(serverId);

	/// <summary>The server at <paramref name="url"/> is saved (as the list's, when its id is already there). Added by its plain Jellyfin address, it has no Silo address (it may be another server now).</summary>
	private SavedServer RememberServer(string url, PublicSystemInfo info, bool typed = true)
	{
		var server = BuildServer(url, info, typed);
		if (!Servers.Contains(server))
		{
			server.SiloUrl = ""; // a saved server's is cleared only once a sign-in at the typed address worked (SettleTyped)
		}

		SaveServer(server);
		return server;
	}

	/// <summary>The server for an address (the list's when its id is there, else a new one) with the address that answered; not added to the list.</summary>
	private SavedServer BuildServer(string url, PublicSystemInfo info, bool typed = true)
	{
		// 1.22 (S3, S4): a saved server's row changes nothing saved. The id an address answers with is public, so a device at a
		// borrowed address can repeat it: until 1.22 a row pressed with "no internet reported" saved that network as the
		// server's own, and every later start there sent the saved sign-in by itself. Only an address the person typed is saved
		if (!typed && Servers.FirstOrDefault(x => x.Id == info.Id) is { } saved)
		{
			return saved;
		}

		// 1.22: a new server's local address is never the one the server reports of itself (LocalAddress: a container's, a
		// loopback, unreachable from here, and used whenever this PC had no network name): the address that answered is kept
		var known = Servers.FirstOrDefault(x => x.Id == info.Id);
		var server = known ?? new SavedServer()
		{
			Id = info.Id ?? "",
			DisplayName = info.ServerName ?? "",
		};

		var networkNames = NetworkNames();
		var isLocalAddress = url.IsLocalUrl() || server.LocalNetworkNames.SequenceEqual(networkNames);

		if (known is not null)
		{
			// 1.22 (the security review's Major 2, and its recheck): an address typed for a server that is already saved changes
			// nothing saved. The id an address answers with is public, so any device can repeat it: the saved address and its
			// network were replaced by the typed address and THIS network before any sign-in (the saved address with a
			// trailing slash was enough), and every later start here sent the saved sign-in by itself. This run's sign-in
			// goes to the typed address, on this network (the saved home address typed is also the row's yes); a new address is saved only
			// after a sign-in there worked (SettleTyped), and the same address on a new network is then offered, not taken
			var now = NetworkNow();
			if (Core.ServerAddressChoice.SameAddress(url, known.LocalUrl))
			{
				Core.ServerAddressChoice.Allow(known.AddressKey(), now); // the saved home address itself: the row's yes too
			}

			Core.ServerAddressChoice.Typed(known.AddressKey(), url, isLocalAddress, now);
		}
		else if (isLocalAddress)
		{
			// keep the address that just answered: the server's own LocalAddress can be unreachable from here
			// (loopback like http://[::1]:8096, a container IP), which made every login fail
			server.LocalUrl = url;
			server.LocalNetworkNames = [.. networkNames];
		}
		else
		{
			server.PublicUrl = url;
		}

		return server;
	}

	/// <summary>
	/// 1.11 (silo, S1): the server for Silo's own address: the list's with that Silo address (a 1.10 one added through Silo keeps its own
	/// address, and with it its users' saved Home and index), else the list's Silo server with that id, else a new one whose own address is
	/// Silo's (local or public by the same rule as any server). Not added to the list (<see cref="CommitSiloServer"/>).
	/// </summary>
	private SavedServer BuildSiloServer(string siloUrl, string? serverId, string name)
	{
		var address = siloUrl.Trim().TrimEnd('/');
		// 1.11.1: never a saved server known to be another one than this Silo's own id (its address now leads elsewhere): a new one then
		var known = Servers.FirstOrDefault(x => SameAddress(x.SiloUrl, address) && !IsAnotherServer(x, serverId))
			?? (serverId is { Length: > 0 } ? Servers.FirstOrDefault(x => x.SiloUrl.Length > 0 && string.Equals(x.Id, serverId, StringComparison.OrdinalIgnoreCase)) : null)
			// the review's Minor 10, with nothing asked of the layer: the same server added in 1.10 by its Jellyfin-layer address, known by
			// what this PC kept of it: a saved sign-in's native session (1.10's "Sign in to Silo too") at this Silo, or of this server's id
			?? Servers.FirstOrDefault(x => KeptNativeSessionIsOf(x, address, serverId) && !IsAnotherServer(x, serverId));
		if (known is not null)
		{
			return known;
		}

		var networkNames = NetworkNames();
		var server = new SavedServer { Id = serverId ?? "", DisplayName = name };
		if (address.IsLocalUrl() || server.LocalNetworkNames.SequenceEqual(networkNames)) // the rule BuildServer keeps for any server
		{
			server.LocalUrl = address;
			server.LocalNetworkNames = [.. networkNames];
		}
		else
		{
			server.PublicUrl = address;
		}

		return server;
	}

	// a saved server whose users keep a native session at this Silo address, or of this Silo's own id (read on this PC, no request)
	private bool KeptNativeSessionIsOf(SavedServer server, string siloAddress, string? serverId) =>
		native is not null && server.Users.Any(user => user.Silo.Length > 0 && native.ReadSaved(user) is { } kept
			&& (SameAddress(kept.SiloUrl, siloAddress) || serverId is { Length: > 0 } && string.Equals(kept.ServerId, serverId, StringComparison.OrdinalIgnoreCase)));

	private static bool SameAddress(string? a, string? b) =>
		!string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) && string.Equals(a.Trim().TrimEnd('/'), b.Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

	/// <summary>Adds the server to the list when it isn't there and saves the list.</summary>
	private void SaveServer(SavedServer server)
	{
		settings.SaveServerDetails();
		if (!Servers.Any(x => x.Id == server.Id))
		{
			RxSchedulers.MainThreadScheduler.Schedule(() =>
			{
				Servers.Add(server);
				HasServers = true;
			});
		}
	}

	/// <summary>A Silo sign-in worked: the server is saved with the Silo address it came from (only now: a failed one leaves nothing).</summary>
	private void CommitSiloServer(SavedServer server, string siloUrl)
	{
		server.SiloUrl = siloUrl.Trim().TrimEnd('/');
		SaveServer(server);
	}

	/// <summary>1.1.4 (states): asks before a saved server goes; set by the page. Without it nothing is removed.</summary>
	public Func<ConfirmPrompt, Task<bool>>? Confirm { get; set; }

	/// <summary>
	/// 1.1.4 (states; layout audit #12): Remove on a saved server's row: after a yes to the same prompt as Settings' Remove
	/// server, the server goes from the list with its saved sign-ins and their saved home pages. Nothing changes on the server.
	/// </summary>
	[RelayCommand]
	private async Task RemoveServer(SavedServer server)
	{
		if (Confirm is not { } confirm || !await confirm(SettingsViewModel.RemoveServerPrompt(server)))
		{
			return;
		}

		// 1.16.1 (hunt BH-1219-m1): the server goes from the list at once; the sessions kept on it (Switch user keeps a Quick
		// Connect one alive) are ended after, each up to 5 s on a slow or offline server, and nothing waits on them
		var users = server.Users.ToList();
		Servers.Remove(server);
		HasServers = Servers.Count > 0;
		settings.ForgetKeptChoices(server); // 1.16.1 (hunt BH-1219-m2)
		try
		{
			if (sessions is not null)
			{
				await sessions.EndKeptSessions(server, users);
			}

			if (native is not null)
			{
				// 1.10 (silo, B0): and the kept native Silo sessions (both sessions go with the server). 1.22 (the review's
				// Major 1): judged by the server itself: it is off the list by now
				await native.ForgetServerAsync(server);
			}
		}
		finally
		{
			// 1.22: and the yes to its local address on this network (after the sessions above were judged by it)
			Core.ServerAddressChoice.Forget(server.AddressKey());
			if (ReferenceEquals(_offered, server))
			{
				ShowOffer(); // its offer goes with it
			}
		}

		foreach (var user in users)
		{
			await homeCache.ForgetLogin(server.Id, user.Username);
		}
	}

	/// <summary>
	/// Which row takes the keyboard after the row at <paramref name="removedIndex"/> went: the one now in its place, the
	/// last one when it was the last, none (the address box) when no server is left.
	/// </summary>
	public static int? FocusAfterRemove(int removedIndex, int remaining) =>
		remaining <= 0 ? null : Math.Clamp(removedIndex, 0, remaining - 1);

	private void ServerDiscovered(DiscoveryInfo info)
	{
		Interlocked.Increment(ref _found);
		var server = Servers.FirstOrDefault(x => x.Id == info.Id) ?? new SavedServer
		{
			Id = info.Id,
			DisplayName = info.Name,
			LocalUrl = info.Address,
			LocalNetworkNames = [.. NetworkNames()]
		};

		if (!Servers.Any(x => x.Id == info.Id))
		{
			RxSchedulers.MainThreadScheduler.Schedule(() =>
			{
				Servers.Add(server);
				HasServers = true;
			});
		}
	}
}
