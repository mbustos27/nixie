using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Helpers;
using FluentFin.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.ViewModels;

/// <summary>
/// Nixie 1.9.1 (silo, step 2a): signing in at a Silo server's own address. Silo serves Jellyfin apps on another address, so Nixie signs in
/// to Silo's own API first (a password, or a code approved elsewhere), picks the profile (a PIN one asks its PIN), asks Silo where its
/// Jellyfin-compatible layer is (<c>connect-info</c>), checks that address with one <c>/System/Info/Public</c>, and signs in there by Quick
/// Connect approved with the native session (or with the same password when Silo says it works there). The saved server is the Jellyfin
/// address, with the Silo address it came from. The native session is ended afterwards; the password is never kept, and the tokens live
/// only as long as the handoff.
/// <para>
/// Nixie 1.10 (silo, B0): the native session is kept beside the Jellyfin one (<see cref="KeepNative"/>: <see cref="SiloSessions"/>) in place
/// of being ended, saved with the sign-in when "Remember me" keeps it (<see cref="RememberMe"/>). And the sign-in runs alongside a
/// Jellyfin sign-in made another way (<see cref="BeginAlongside"/>: the server's details, "Sign in to Silo too"): the native sign-in and the
/// profile only, the Jellyfin session kept as it is.
/// </para>
/// <para>
/// Nixie 1.11 (silo, S1): Add server at Silo's own address is a native sign-in, the app's session (<see cref="FinishNativeAsync"/>): the
/// contract is checked first (getSystemInfo), then the password or a code, the profile (a PIN one asks its PIN, once per press), and the
/// session goes to the auth service (<see cref="IJellyfinAuthenticationService.SignInToSilo"/>). Nothing is asked of Silo's
/// Jellyfin-compatible layer: 2a's handoff (connect-info, approve-handoff, its address steps) is gone from it.
/// </para>
/// </summary>
public partial class SiloSignInViewModel(IJellyfinAuthenticationService authentication, ILogger<SiloSignInViewModel>? logger = null) : ObservableObject
{
	public const string WrongPassword = "Wrong username or password. Check both (the password is case-sensitive) and try again, or use a code instead.";

	/// <summary>
	/// 1.12.3 (QOL pass 2, item 4): why, and what to try, with the rule that comes next (Silo's verifyProfilePIN: the fifth wrong
	/// PIN within five minutes locks the profile for five minutes; Silo says nothing of how many are left).
	/// </summary>
	public const string WrongPin = "That PIN isn't right. Check it and try again, or pick another profile. Five wrong PINs within five minutes lock this profile for five minutes.";

	public const string CodeExpired = "The code expired. Use a code again to get a new one.";

	public const string CodeDenied = "The sign-in was declined on the other device. Use a code again to start over.";

	/// <summary>1.11 (silo, S1): the account lists no profile to act as.</summary>
	public const string NoProfiles = "This Silo account has no profile Nixie can use. Try again; if it keeps happening, the app's log has the details.";

	/// <summary>1.11 (silo, S1): the native sign-in worked on Silo but couldn't become the app's session.</summary>
	public const string FinishFailed = "Nixie couldn't finish signing in to Silo. Try again; if it keeps happening, the app's log has the details.";

	/// <summary>
	/// 1.11 (silo, S1): five wrong PINs lock the profile for five minutes (429 with Retry-After): how long, when Silo said. Never retried by
	/// itself: every check counts toward the lockout.
	/// </summary>
	public static string PinLocked(TimeSpan? retryAfter) => retryAfter is { } wait && wait > TimeSpan.Zero
		? $"Too many wrong PINs. This profile is locked for about {Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes))} minute{(Math.Ceiling(wait.TotalMinutes) > 1 ? "s" : "")}; try again then, or pick another profile."
		: "Too many wrong PINs. This profile is locked for a few minutes; try again then, or pick another profile.";

	/// <summary>
	/// 1.12.3 (QOL pass 2, item 4): Silo was too busy to check the PIN (503): not a lockout, and not the PIN's fault. Never
	/// retried by itself (every check may count).
	/// </summary>
	public static string PinCheckBusy(TimeSpan? retryAfter) => retryAfter is { } wait && wait > TimeSpan.Zero
		? $"Silo was too busy to check the PIN just now. Try again in about {(wait.TotalSeconds < 60 ? $"{Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds))} seconds" : $"{(int)Math.Ceiling(wait.TotalMinutes)} minute{(Math.Ceiling(wait.TotalMinutes) > 1 ? "s" : "")}")}."
		: "Silo was too busy to check the PIN just now. Wait a moment, then try again.";

	/// <summary>
	/// 1.12.3: a PIN check Silo refused with a pause asked for: its 429 is the profile's lockout (five wrong PINs), its 503 being
	/// too busy to check (it said "locked" for both before).
	/// </summary>
	public static string PinRefused(SiloException refused) => refused.Status == 503 ? PinCheckBusy(refused.RetryAfter) : PinLocked(refused.RetryAfter);

	/// <summary>1.10 (silo, B0): "Sign in to Silo too" signed in, but the session couldn't be kept on this PC (it is ended).</summary>
	public const string KeepFailed = "Nixie signed in to Silo but couldn't keep the sign-in on this PC. Try again; if it keeps happening, the app's log has the details.";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsClosed))]
	public partial bool IsOpen { get; set; }

	public bool IsClosed => !IsOpen;

	/// <summary>Silo's own address, as typed.</summary>
	[ObservableProperty]
	public partial string SiloAddress { get; set; } = "";

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(SignInCommand))]
	public partial string Username { get; set; } = "";

	/// <summary>Held only while the page is open: sent to Silo's own sign-in only; never saved or logged.</summary>
	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(SignInCommand))]
	public partial string Password { get; set; } = "";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsIdle), nameof(ShowForm))]
	[NotifyCanExecuteChangedFor(nameof(SignInCommand), nameof(UseCodeCommand), nameof(ContinueCommand))]
	public partial bool IsBusy { get; set; }

	public bool IsIdle => !IsBusy;

	[ObservableProperty]
	public partial string StatusText { get; set; } = "";

	/// <summary>1.10 (silo, B0): "Remember me": the sign-in (both sessions) is kept for the next start, as the sign-in page's box keeps a Jellyfin one.</summary>
	[ObservableProperty]
	public partial bool RememberMe { get; set; }

	/// <summary>1.10 (silo, B0): the sign-in runs beside a Jellyfin sign-in already made (<see cref="BeginAlongside"/>): no handoff, no server saved.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ShowRemember))]
	public partial bool Alongside { get; set; }

	/// <summary>The Remember me box shows for an Add server sign-in only (alongside, the Jellyfin sign-in decided it already).</summary>
	public bool ShowRemember => !Alongside;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasError))]
	public partial string ErrorMessage { get; set; } = "";

	public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

	/// <summary>The code to enter on the other device, in two groups ("4821 7730").</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ShowCode), nameof(ShowForm), nameof(SpokenCode))]
	public partial string UserCode { get; set; } = "";

	[ObservableProperty]
	public partial string VerificationUri { get; set; } = "";

	public bool ShowCode => UserCode.Length > 0;

	/// <summary>What Narrator reads for the code: digit by digit.</summary>
	public string SpokenCode => string.Join(' ', UserCode.Where(c => !char.IsWhiteSpace(c)));

	public ObservableCollection<SiloProfile> Profiles { get; } = [];

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ShowPin))]
	public partial SiloProfile? SelectedProfile { get; set; }

	[ObservableProperty]
	public partial string Pin { get; set; } = "";

	/// <summary>More than one profile (or a PIN one): the page asks which, and the PIN, before it goes on.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ShowForm), nameof(ShowPin))]
	public partial bool ChoosingProfile { get; set; }

	public bool ShowPin => ChoosingProfile && SelectedProfile is { HasPin: true };

	/// <summary>The name and password boxes (and Use a code) are showing: no code, profile choice or address step is in the way.</summary>
	public bool ShowForm => IsIdle && !ShowCode && !ChoosingProfile;

	// ---- seams (tests) ----
	// the review's nit: the panel's native requests on a budget too (a pause Silo asks for holds them all); before a sign-in there is no
	// account yet, so the Silo address's own (Sign in to Silo too gives the account's, BeginAlongside)
	internal Func<string, SiloApi> CreateApi { get; set; } = address => new SiloApi(SharedHttp, address, SiloBudget.For("silo-sign-in:" + address.TrimEnd('/').ToLowerInvariant()));

	/// <summary>
	/// 1.11 (silo, S1): the server for Silo's own address (the list's when it is that server: <see cref="SelectServerViewModel"/>'s rule),
	/// with its id (getServerIdentity; null when not known) and name (the server's branding, else "Silo"); not saved yet
	/// (<see cref="CommitServer"/>).
	/// </summary>
	internal Func<string, string?, string, SavedServer> BuildServer { get; set; } = (_, _, _) => throw new InvalidOperationException("no server list");

	/// <summary>Saves the server that was signed in to, with the Silo address it came from.</summary>
	internal Action<SavedServer, string> CommitServer { get; set; } = (_, _) => throw new InvalidOperationException("no server list");

	internal Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

	/// <summary>
	/// 1.10 (silo, B0): where a native session that worked goes, to be kept beside the Jellyfin sign-in (<see cref="SiloSessions.KeepAsync"/>,
	/// set by the page's owner). Null: the session is ended once the handoff is made, as 1.9.1 did.
	/// </summary>
	internal Func<SiloKept, bool, Task>? KeepNative { get; set; } // 1.10: with "Remember me" (the review's Minor 3: off, nothing is written)

	/// <summary>
	/// 1.10 (silo, the review's Minor 9): for "Sign in to Silo too", whether the Silo signed in to is the server Nixie is signed in to here
	/// (its connect-info: the Jellyfin address it names); a different one is refused, nothing kept. Null: not asked.
	/// </summary>
	internal Func<SiloConnectInfo, bool>? SameServer { get; set; }

	/// <summary>1.10 (silo, the review's Minor 9): "Sign in to Silo too" at a Silo that isn't this server.</summary>
	public const string NotThisServer = "That Silo server isn't the server Nixie is signed in to here (its address for apps like Nixie is another one), so the sign-in wasn't kept. Enter the Silo address of this server.";

	/// <summary>
	/// 1.10 (silo, B2's review of B0): "Sign in to Silo too" as another account or profile than the Jellyfin user Nixie is signed in as
	/// (<paramref name="jellyfinUser"/>: the layer's name, which the Username box takes as it is, "name#profile" too).
	/// </summary>
	public static string NotThisProfile(string jellyfinUser) => string.IsNullOrWhiteSpace(jellyfinUser)
		? "Nixie can't tell which Silo profile it is signed in as here, so the sign-in wasn't kept."
		: $"Nixie is signed in here as {jellyfinUser.Trim()}, and this Silo sign-in is another account or profile, so it wasn't kept. Sign in to Silo as {jellyfinUser.Trim()}.";

	internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

	/// <summary>The longest any wait goes on for, whatever Silo asks (Retry-After, poll_after).</summary>
	internal static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(60);

	internal static TimeSpan Clamp(TimeSpan wait) => wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > LongestWait ? LongestWait : wait;

	/// <summary>The one request that tells Silo's own address: <c>GET /api/v2/system/info</c> (see <see cref="SiloApi.DetectAsync"/>).</summary>
	internal static async Task<bool> Detect(string address, CancellationToken ct) => await Detect(address, ct, null);

	/// <summary>1.11 (silo, S1): the same, its outcome one line of <paramref name="log"/> (the status, not JSON, not Silo's shape, timed out).</summary>
	internal static async Task<bool> Detect(string address, CancellationToken ct, ILogger? log) => await DetectAt(address, ct, log) is not null;

	/// <summary>
	/// 1.11 (silo, S1; the review of b2): where Silo's own address answered as Silo: <paramref name="address"/>, or where its one same-host
	/// redirect led (http to https); null when it isn't Silo's.
	/// </summary>
	internal static async Task<string?> DetectAt(string address, CancellationToken ct, ILogger? log)
	{
		var api = new SiloApi(SharedHttp, address);
		return await api.DetectAsync(ct, log) is null ? null : api.RedirectedTo ?? address.Trim().TrimEnd('/');
	}

	/// <summary>1.11.1: Silo's own id at <paramref name="address"/> (<c>system/identity</c>, public, no sign-in); null when it names none.</summary>
	internal static Task<string?> IdentityAt(string address, CancellationToken ct) => new SiloApi(SharedHttp, address.Trim().TrimEnd('/')).IdentityAsync(ct);

	private static readonly HttpClient SharedHttp = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(8), AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };

	/// <summary>A step has a new first control: the page puts the keyboard there ("username", "profile", "code", "address", "confirm").</summary>
	public event EventHandler<string>? FocusRequested;

	private void Focus(string target) => FocusRequested?.Invoke(this, target);

	// ---- the handoff's state: ended with it ----
	private SiloApi? _api;
	private string? _token;
	private string? _refresh; // 1.10 (silo, B0): the refresh token, and how long the access token lives
	private int _expiresIn;
	private string? _profileId;
	private string? _profileToken;
	private string? _profileName;
	private string? _wantedProfile; // 1.9.1 leftovers: the profile typed after a # in the name ("name#profile"), asked for once the profiles are known
	private IReadOnlyList<SiloProfile>? _listed; // 1.10 (B2's review): the account's profiles, as asked once
	private string? _jellyfinUser; // 1.10 (B2's review): "Sign in to Silo too": the Jellyfin user signed in as (the layer's name: its profile)
	private SiloConnectInfo? _info;
	private string? _accountId; // 1.11 (silo, S1): the account the session is (the token pair's user, else account/me)
	private string? _accountName;
	private string? _deviceCode;
	private string _siloUrl = "";
	private CancellationTokenSource? _running;

	/// <summary>Opens the sign-in for Silo's own address (<paramref name="siloAddress"/> answered /api/v2/system/info, or said so in its page).</summary>
	public void Begin(string siloAddress) => Begin(siloAddress, null, null);

	/// <summary>
	/// 1.11 (silo, S1): opens the sign-in for a saved Silo server: with the name its saved sign-in had (<paramref name="username"/>: the
	/// layer's "name#profile" picks that profile) and the line that says why it is asked (<paramref name="message"/>: a 1.10 sign-in through
	/// Silo's layer with no native session, asked once; a session Silo ended).
	/// </summary>
	public void Begin(string siloAddress, string? username, string? message)
	{
		_running?.Cancel();
		_ = EndEverythingAsync();
		_siloUrl = siloAddress.Trim().TrimEnd('/');
		SiloAddress = _siloUrl;
		Reset();
		Alongside = false;
		_jellyfinUser = null;
		if (username is not null)
		{
			Username = username.Trim();
			RememberMe = Username.Length > 0; // a saved sign-in's name: it was remembered (unticked, the next start would sign in as nobody)
		}

		ErrorMessage = message ?? "";
		IsOpen = true;
		logger?.LogInformation("[silo] sign-in opened for {Url}", BridgeRedaction.ServerForLog(_siloUrl));
		Focus(username is { Length: > 0 } ? "password" : "username");
	}

	/// <summary>
	/// 1.10 (silo, B0): "Sign in to Silo too": Silo's own address (<paramref name="siloAddress"/>, checked by the caller) signed in to
	/// natively beside the Jellyfin sign-in in use, which stays as it is: the name and password (or a code), the profile, and the session
	/// goes to <paramref name="keep"/>. No handoff, no server saved. B2's review: only as <paramref name="jellyfinUser"/> (the Jellyfin
	/// user's name at the layer): its account, and its profile, preselected and required (<see cref="SiloLayerUser"/>).
	/// </summary>
	public void BeginAlongside(string siloAddress, string? jellyfinUser, Func<SiloKept, Task> keep, Func<SiloConnectInfo, bool>? sameServer = null, SiloBudget? budget = null)
	{
		Begin(siloAddress);
		Alongside = true;
		_jellyfinUser = jellyfinUser;
		KeepNative = (kept, _) => keep(kept); // the Jellyfin sign-in in use decides whether it is kept (the caller's keep)
		SameServer = sameServer;
		if (budget is not null)
		{
			CreateApi = address => new SiloApi(SharedHttp, address, budget); // the account's one budget
			_api = null;
		}
	}

	/// <summary>The sign-in is over (signed in, or cancelled): the page goes, and nothing typed stays.</summary>
	private void Close()
	{
		IsOpen = false;
		Password = "";
		Pin = "";
	}

	private void Reset()
	{
		Password = "";
		Pin = "";
		ErrorMessage = "";
		StatusText = "";
		UserCode = "";
		VerificationUri = "";
		Profiles.Clear();
		SelectedProfile = null;
		ChoosingProfile = false;
		IsBusy = false;
	}

	private bool CanSignIn() => IsIdle && Username.Trim().Length > 0 && Password.Length > 0;

	[RelayCommand(CanExecute = nameof(CanSignIn))]
	private async Task SignIn()
	{
		var run = Start();
		try
		{
			await EndSessionAsync(); // nothing of an earlier try stays: a token, a profile, a PIN
			var name = Username.Trim();
			if (name.IndexOf('#') is > 0 and var hash)
			{
				// "name#profile" is the Jellyfin layer's form: the name signs in, and the profile is picked for it below
				_wantedProfile = name[(hash + 1)..].Trim() is { Length: > 0 } wanted ? wanted : null;
				name = name[..hash].Trim();
			}

			var password = Password;
			var api = Api();
			if (!await ContractUsableAsync(api, run.Token))
			{
				return;
			}

			SetStatus("Signing in to Silo…");
			var session = await api.LoginAsync(name, password, run.Token);
			if (run.Token.IsCancellationRequested)
			{
				await api.LogoutAsync(session.AccessToken); // left meanwhile: a token we know is never left signed in
				return;
			}

			_token = session.AccessToken;
			(_refresh, _expiresIn) = (session.RefreshToken, session.ExpiresIn); // 1.10 (silo, B0)
			(_accountId, _accountName) = (session.AccountId, session.AccountName ?? name); // 1.11 (silo, S1)
			logger?.LogInformation("[silo] signed in natively");
			await ChooseProfile(run.Token);
		}
		catch (SiloException ex)
		{
			await FailAsync(ex);
		}
		catch (OperationCanceledException)
		{
			// Cancel or leaving: LeaveAsync ends the session
		}
		finally
		{
			Stop(run);
		}
	}

	[RelayCommand(CanExecute = nameof(IsIdle))]
	private async Task UseCode()
	{
		var run = Start();
		try
		{
			await EndSessionAsync();
			var api = Api();
			if (!await ContractUsableAsync(api, run.Token))
			{
				return;
			}

			SetStatus("Asking Silo for a code…");
			var start = await api.StartDeviceAsync(run.Token);
			_deviceCode = start.DeviceCode;
			if (run.Token.IsCancellationRequested)
			{
				await CancelDeviceCodeAsync();
				return;
			}

			UserCode = SpacedCode(start.UserCode);
			VerificationUri = start.VerificationUri;
			SetStatus("Waiting for the code to be entered…");
			Focus("code");
			logger?.LogInformation("[silo] a device code was issued (expires in {Seconds} s)", start.ExpiresIn);
			var deadline = Now().AddSeconds(Math.Max(1, start.ExpiresIn));
			var wait = Clamp(TimeSpan.FromSeconds(start.Interval));
			while (true)
			{
				await Delay(wait, run.Token);
				if (Now() >= deadline)
				{
					await FailAsync(CodeExpired);
					return;
				}

				SiloDevicePoll poll;
				try
				{
					poll = await api.PollDeviceAsync(start.DeviceCode, run.Token);
				}
				catch (SiloException busy) when (busy.Failure is SiloFailure.Busy)
				{
					wait = Clamp(busy.RetryAfter ?? TimeSpan.FromSeconds(start.Interval * 2));
					continue;
				}

				if (poll.AccessToken is { Length: > 0 } token)
				{
					_deviceCode = null; // collected: nothing left to withdraw
					if (run.Token.IsCancellationRequested)
					{
						await api.LogoutAsync(token);
						return;
					}

					_token = token;
					(_refresh, _expiresIn) = (poll.RefreshToken, poll.ExpiresIn); // 1.10 (silo, B0)
					_profileId = string.IsNullOrEmpty(poll.ProfileId) ? null : poll.ProfileId;
					_profileToken = string.IsNullOrEmpty(poll.ProfileToken) ? null : poll.ProfileToken;
					(_accountId, _accountName) = (poll.AccountId, poll.AccountName); // 1.11 (silo, S1)
					break;
				}

				switch (poll.Status)
				{
					case "denied" or "canceled":
						_deviceCode = null;
						await FailAsync(CodeDenied);
						return;
					case "expired" or "consumed":
						_deviceCode = null;
						await FailAsync(CodeExpired);
						return;
				}

				wait = Clamp(TimeSpan.FromSeconds(poll.PollAfter));
			}

			UserCode = "";
			VerificationUri = "";
			logger?.LogInformation("[silo] the device code was approved");
			await ChooseProfile(run.Token);
		}
		catch (SiloException ex)
		{
			await FailAsync(ex);
		}
		catch (OperationCanceledException)
		{
			// Cancel or leaving
		}
		finally
		{
			Stop(run);
		}
	}

	/// <summary>The profile the sign-in acts as: the one the code was approved for, the only one, or the one the user picks (a PIN one asks its PIN first).</summary>
	private async Task ChooseProfile(CancellationToken ct)
	{
		if (_profileId is not null)
		{
			// 1.11 (silo, S1; the base merge's find): a code approved for a profile names only its id: the profiles are listed once, so it is
			// saved and shown with its own name (and known to be the primary, or not)
			await NameTheApprovedProfile(ct);
			await Next(ct);
			return;
		}

		SetStatus("Looking up the profiles…");
		var profiles = await Api().ProfilesAsync(_token!, ct);
		_listed = profiles;
		if (profiles.Count == 0)
		{
			await FailAsync(NoProfiles);
			return;
		}

		if (Alongside)
		{
			await ChooseOwnProfile(profiles, ct);
			return;
		}

		if (profiles.Count == 1 && !profiles[0].HasPin)
		{
			_profileId = profiles[0].Id;
			_profileName = profiles[0].IsPrimary ? null : profiles[0].Name;
			await Next(ct);
			return;
		}

		var wanted = _wantedProfile is null ? null : profiles.FirstOrDefault(x => string.Equals(x.Name, _wantedProfile, StringComparison.OrdinalIgnoreCase));
		if (wanted is { HasPin: false })
		{
			// typed with the name: no question to ask
			_profileId = wanted.Id;
			_profileName = wanted.IsPrimary ? null : wanted.Name;
			await Next(ct);
			return;
		}

		Profiles.Clear();
		foreach (var profile in profiles)
		{
			Profiles.Add(profile);
		}

		SelectedProfile = wanted ?? profiles.FirstOrDefault(x => x.IsPrimary && !x.HasPin) ?? profiles[0];
		StatusText = "";
		if (_wantedProfile is not null && wanted is null)
		{
			ErrorMessage = $"There is no profile called \"{_wantedProfile}\". Pick one."; // kept: Stop() clears only the status
		}

		ChoosingProfile = true;
		Focus("profile");
	}

	/// <summary>
	/// 1.11 (silo, S1): the profile a code was approved for, named from the account's profiles (listed once; a session bound to a profile that
	/// may not list them keeps the id alone, and fails safe: shown as the account's).
	/// </summary>
	private async Task NameTheApprovedProfile(CancellationToken ct)
	{
		try
		{
			_listed ??= await Api().ProfilesAsync(_token!, ct);
		}
		catch (SiloException ex) when (ex.Failure is SiloFailure.Other or SiloFailure.Refused)
		{
			logger?.LogInformation("[silo] the code's profile couldn't be named ({Status}); it is kept by its id", ex.Status);
			return;
		}

		if (_listed.FirstOrDefault(x => x.Id == _profileId) is { } listed)
		{
			_profileName = listed.IsPrimary ? null : listed.Name;
		}
	}

	/// <summary>
	/// 1.10 (silo, B2's review of B0): "Sign in to Silo too" is for the Jellyfin user's own profile, never another: it is chosen with no
	/// question when it has no PIN, else it is the only one offered (its PIN asked). The primary profile preselected took the household's
	/// for a Jellyfin user signed in as "name#Kid". None (or another typed after a #): said, nothing kept.
	/// </summary>
	private async Task ChooseOwnProfile(IReadOnlyList<SiloProfile> profiles, CancellationToken ct)
	{
		var own = SiloLayerUser.ProfileOf(profiles, _jellyfinUser);
		if (own is null || _wantedProfile is not null && !string.Equals(_wantedProfile, own.Name, StringComparison.OrdinalIgnoreCase))
		{
			logger?.LogWarning("[silo] Sign in to Silo too: no profile of this account is the Jellyfin user's; nothing kept");
			await FailAsync(NotThisProfile(_jellyfinUser ?? ""));
			return;
		}

		if (!own.HasPin)
		{
			_profileId = own.Id;
			_profileName = own.IsPrimary ? null : own.Name;
			await Next(ct);
			return;
		}

		Profiles.Clear();
		Profiles.Add(own);
		SelectedProfile = own;
		StatusText = "";
		ChoosingProfile = true;
		Focus("profile");
	}

	/// <summary>
	/// 1.10 (silo, B2's review of B0): whether the native session is the Jellyfin user's: its account (account/me's username, or its name
	/// at the server's directory) and its profile (the one chosen, the code was approved for, is <see cref="SiloLayerUser.ProfileOf"/>).
	/// </summary>
	private async Task<bool> IsTheJellyfinUsersAsync(CancellationToken ct)
	{
		if (_jellyfinUser is not { Length: > 0 } user || _profileId is null)
		{
			return false;
		}

		SetStatus("Checking it's the same profile…");
		var account = await Api().AccountNameAsync(_token!, ct);
		if (!SiloLayerUser.IsAccountOf(user, account, _info?.DirectoryUsername))
		{
			return false;
		}

		var profiles = _listed ??= await Api().ProfilesAsync(_token!, ct);
		return SiloLayerUser.ProfileOf(profiles, user) is { } own && own.Id == _profileId;
	}

	private bool CanContinue() => IsIdle && ChoosingProfile && SelectedProfile is not null;

	[RelayCommand(CanExecute = nameof(CanContinue))]
	private async Task Continue()
	{
		var run = Start();
		var verified = false;
		try
		{
			var profile = SelectedProfile!;
			string? pin = null;
			if (profile.HasPin)
			{
				pin = Pin;
				if (pin.Length == 0)
				{
					// 1.12.3 (QOL pass 2, item 4): nothing typed isn't a wrong PIN (it said so); nothing is sent, as Who's watching does
					await FailKeepProfileAsync(SiloProfilePickerViewModel.EnterPin);
					return;
				}

				SetStatus("Checking the PIN…");
				var proof = await Api().VerifyPinAsync(_token!, profile.Id, pin, run.Token);
				if (proof is null)
				{
					await FailKeepProfileAsync(WrongPin);
					return;
				}

				_profileToken = proof.Length > 0 ? proof : null;
			}

			verified = true;
			_profileId = profile.Id;
			_profileName = profile.IsPrimary ? null : profile.Name;
			ChoosingProfile = false;
			await Next(run.Token);
		}
		catch (SiloException ex) when (!verified)
		{
			// the PIN check itself failed (the network, a pause, the profile locked after five wrong PINs): the choice stays; never asked again by itself
			await FailKeepProfileAsync(ex.Failure == SiloFailure.Busy && SelectedProfile is { HasPin: true } ? PinRefused(ex) : Describe(ex), ex);
		}
		catch (SiloException ex)
		{
			await FailAsync(ex);
		}
		catch (OperationCanceledException)
		{
			// Cancel or leaving
		}
		finally
		{
			Stop(run);
		}
	}

	/// <summary>
	/// 1.10 (silo, B0): the profile is chosen: the session kept beside the Jellyfin sign-in (alongside). 1.11 (silo, S1): Add server, the
	/// native sign-in becomes the app's session (<see cref="FinishNativeAsync"/>).
	/// </summary>
	private async Task Next(CancellationToken ct)
	{
		if (!Alongside)
		{
			await FinishNativeAsync(ct);
			return;
		}

		ct.ThrowIfCancellationRequested();
		if (SameServer is { } same)
		{
			SetStatus("Checking it's this server…");
			_info = await Api().ConnectInfoAsync(_token!, ct);
			if (!same(_info))
			{
				logger?.LogWarning("[silo] Sign in to Silo too: that Silo names another Jellyfin address than the server signed in to; nothing kept");
				await FailAsync(NotThisServer);
				return;
			}
		}

		// B2's review: kept only for the Jellyfin user's own account and profile (a code approved for another profile, another account)
		if (!await IsTheJellyfinUsersAsync(ct))
		{
			logger?.LogWarning("[silo] Sign in to Silo too: another account or profile than the Jellyfin user's; nothing kept");
			await FailAsync(NotThisProfile(_jellyfinUser ?? ""));
			return;
		}

		if (await KeepSessionAsync())
		{
			logger?.LogInformation("[silo] signed in to Silo beside the Jellyfin sign-in");
			Close();
		}
		else
		{
			await FailAsync(KeepFailed);
		}
	}

	/// <summary>
	/// 1.10 (silo, B0): the native session handed to <see cref="KeepNative"/> (kept beside the Jellyfin sign-in): its tokens are no longer
	/// this page's, so nothing here ends it. False when there is nowhere to keep it (or keeping failed): it is ended as before.
	/// </summary>
	private async Task<bool> KeepSessionAsync()
	{
		if (KeepNative is not { } keep || _token is not { Length: > 0 } token || _profileId is not { Length: > 0 } profile)
		{
			return false;
		}

		// 1.11 base (B2 on B0's rule): the profile as listed, when it was: a code approved for "Kid" names it too (it set only the id), and
		// the primary keeps its own name, so the recommendations' profile check (SiloSessions.ActsAs) can tell "account#Main" is it
		var listed = _listed?.FirstOrDefault(x => x.Id == profile);
		var kept = SiloKept.From(_siloUrl, new SiloSession(token, _refresh, _expiresIn), profile, _profileToken, listed is null ? _profileName : listed.IsPrimary ? null : listed.Name, Now())
			with { PrimaryName = listed is { IsPrimary: true } ? listed.Name : null };
		// the review's Minor 8: handed over before the keep is awaited, so a leave meanwhile (Unloaded, Escape) can't sign the session
		// out from under it; given back when the keep fails, so the failure's path ends it
		var refresh = _refresh;
		_token = _refresh = null;
		try
		{
			await keep(kept, RememberMe);
		}
		catch (Exception ex)
		{
			logger?.LogWarning("[silo] the native session couldn't be kept ({Error}); it is ended", ex.GetType().Name);
			(_token, _refresh) = (token, refresh);
			return false;
		}

		return true;
	}

	/// <summary>
	/// 1.11 (silo, S1): Add server: the native sign-in is the app's session. The account (named by the sign-in, else account/me), the server
	/// (its identity and name, public reads), then the auth service makes the session the app's and opens the shell; the server is saved
	/// only then. The tokens are the sign-in's from the moment they are handed over: given back (and ended) only when it fails.
	/// </summary>
	private async Task FinishNativeAsync(CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		SetStatus("Opening Silo…");
		var api = Api();
		if (_accountId is not { Length: > 0 } || string.IsNullOrWhiteSpace(_accountName))
		{
			var account = await api.AccountAsync(_token!, ct);
			(_accountId, _accountName) = (account.Id, string.IsNullOrWhiteSpace(account.Username) ? _accountName : account.Username);
		}

		var serverId = await Public(() => api.IdentityAsync(ct));
		var serverName = await Public(() => api.ServerNameAsync(ct)) ?? "Silo";
		ct.ThrowIfCancellationRequested();
		var server = BuildServer(_siloUrl, serverId, serverName); // nothing asked of the layer (not even connect-info): the coordinator's rule
		var listed = _listed?.FirstOrDefault(x => x.Id == _profileId);
		var profile = listed ?? new SiloProfile(_profileId!, _profileName ?? "", HasPin: _profileToken is not null, IsPrimary: _profileName is null);
		var kept = SiloKept.From(_siloUrl, new SiloSession(_token!, _refresh, _expiresIn) { AccountId = _accountId }, _profileId!, _profileToken, profile.IsPrimary ? null : profile.Name, Now())
			with { PrimaryName = profile.IsPrimary && profile.Name.Length > 0 ? profile.Name : null, ServerId = serverId };
		var savedName = JellyfinAuthenticationService.SavedNameFor(_accountName ?? "", profile);

		// handed over before it is awaited (the review's Minor 8, as KeepSessionAsync): the shell it opens leaves this page, whose leave must
		// not sign the session out from under it
		var (token, refresh) = (_token, _refresh);
		_token = _refresh = null;
		string? error;
		try
		{
			error = await HandingOver(() => authentication.SignInToSilo(server, kept, savedName, RememberMe));
		}
		catch (Exception ex)
		{
			logger?.LogWarning("[silo] the native sign-in couldn't become the session ({Error})", ex.GetType().Name);
			error = FinishFailed;
		}

		if (error is null)
		{
			CommitServer(server, _siloUrl);
			logger?.LogInformation("[silo] signed in natively: the native session is the app's");
			Close();
			return;
		}

		(_token, _refresh) = (token, refresh); // given back: the failure's path ends it
		await FailAsync(error);
	}

	// a public read that only names the server: its failure (a route this Silo lacks, a pause) leaves the name or id unknown, never the sign-in
	private async Task<string?> Public(Func<Task<string?>> read)
	{
		try
		{
			return await read();
		}
		catch (SiloException ex) when (ex.Failure != SiloFailure.UpgradeRequired)
		{
			logger?.LogInformation("[silo] a public detail of the server couldn't be read ({Status}); it is left out", ex.Status);
			return null;
		}
	}

	/// <summary>
	/// 1.11 (silo, S1): the contract, checked before any sign-in (getSystemInfo): only api_major 2; a server that wants a newer Nixie says
	/// "update Nixie", one older than Nixie's API says so; a digest that differs is logged only. False (said) when the sign-in can't go on.
	/// </summary>
	private async Task<bool> ContractUsableAsync(SiloApi api, CancellationToken ct)
	{
		SetStatus("Checking Silo…");
		var verdict = SiloContract.Check(await api.SystemInfoAsync(ct), logger);
		if (SiloContract.Words(verdict) is { } words)
		{
			await FailAsync(words);
			return false;
		}

		return true;
	}

	[RelayCommand]
	private Task Cancel() => LeaveAsync();

	/// <summary>
	/// Cancel, and the page being left: whatever is running stops, a device code is withdrawn (cancelDeviceLogin), the native session
	/// is ended (logout), and the panel closes with nothing typed left. Safe to call again.
	/// </summary>
	public async Task LeaveAsync()
	{
		if (_handingOver)
		{
			// 1.10 (silo, B0): the Jellyfin sign-in under way opens the shell, which leaves this page: the native session is that
			// sign-in's to keep (or to end, when it fails), not this leave's (the first silo-native harness run: it was signed out here,
			// before the sign-in could keep it)
			Close();
			return;
		}

		_running?.Cancel();
		await EndEverythingAsync();
		Close();
		Reset();
	}

	// 1.10 (silo, B0): a Jellyfin sign-in is under way that opens the shell when it works (and so leaves this page)
	private bool _handingOver;

	private async Task<T> HandingOver<T>(Func<Task<T>> signIn)
	{
		_handingOver = true;
		try
		{
			return await signIn();
		}
		finally
		{
			_handingOver = false;
		}
	}

	private async Task EndEverythingAsync()
	{
		await CancelDeviceCodeAsync();
		await EndSessionAsync();
	}

	private (CancellationTokenSource Source, CancellationToken Token) Start()
	{
		_running?.Cancel();
		var source = new CancellationTokenSource();
		_running = source;
		ErrorMessage = ""; // cleared at every action, so the next error opens (and is announced) again
		IsBusy = true;
		return (source, source.Token);
	}

	private void Stop((CancellationTokenSource Source, CancellationToken Token) run)
	{
		if (ReferenceEquals(_running, run.Source))
		{
			_running = null;
			IsBusy = false;
			StatusText = "";
		}

		run.Source.Dispose();
	}

	private void SetStatus(string text) => StatusText = text;

	private SiloApi Api() => _api ??= CreateApi(_siloUrl);

	/// <summary>A failure after the sign-in began: the session ends, the profile choice and the PIN are forgotten, and the form is back.</summary>
	private async Task FailAsync(string message)
	{
		ErrorMessage = message;
		StatusText = "";
		UserCode = "";
		VerificationUri = "";
		ChoosingProfile = false;
		await EndEverythingAsync();
		Focus("username");
	}

	private Task FailAsync(SiloException ex)
	{
		SiloUpgrade.Notice(ex); // 1.11 (silo, S1): 410/426 client_upgrade_required: S2's signal too (the shell's "update Nixie")
		logger?.LogWarning("[silo] a native request failed ({Failure} {Status})", ex.Failure, ex.Status);
		return FailAsync(Describe(ex));
	}

	/// <summary>A wrong PIN (or a PIN check that could not be made): the session and the choice stay for another try.</summary>
	private Task FailKeepProfileAsync(string message, SiloException? ex = null)
	{
		if (ex is not null)
		{
			logger?.LogWarning("[silo] the PIN check failed ({Failure} {Status})", ex.Failure, ex.Status);
		}

		ErrorMessage = message;
		StatusText = "";
		Focus("profile");
		return Task.CompletedTask;
	}

	/// <summary>The words for a refusal from Silo's own API.</summary>
	internal static string Describe(SiloException ex) => ex.Failure switch
	{
		SiloFailure.Refused => WrongPassword,
		SiloFailure.Busy => JellyfinAuthenticationService.TooManyRequests(ex.RetryAfter),
		SiloFailure.Unreachable => "Can't reach this Silo server. Check that this PC can reach it (VPN, firewall), then try again.",
		SiloFailure.Malformed => "Silo's answer wasn't what Nixie expected. Try again; if it keeps happening, the app's log has the details.",
		SiloFailure.UpgradeRequired => SiloContract.UpdateNixie, // 1.11 (silo, S1): 426, or 410 client_upgrade_required
		_ => "Silo refused the sign-in. Try again; if it keeps happening, the app's log has the details.",
	};

	private static string SpacedCode(string code)
	{
		var digits = new string(code.Where(char.IsLetterOrDigit).ToArray());
		return digits.Length == 8 ? $"{digits[..4]} {digits[4..]}" : code;
	}

	/// <summary>Withdraws a device code nobody should approve any more (cancelDeviceLogin), bounded; nothing when none is out.</summary>
	private async Task CancelDeviceCodeAsync()
	{
		var (api, code) = (_api, _deviceCode);
		_deviceCode = null;
		if (api is not null && code is not null)
		{
			using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(5));
			await api.CancelDeviceAsync(code, bound.Token);
		}
	}

	/// <summary>Ends the native session on Silo (sign out) and forgets its tokens, the profile, the PIN and the password.</summary>
	private async Task EndSessionAsync()
	{
		var (api, token) = (_api, _token);
		_token = _refresh = _profileId = _profileToken = _profileName = _wantedProfile = _accountId = _accountName = null;
		_expiresIn = 0;
		_info = null;
		_listed = null;
		if (api is not null && token is not null)
		{
			using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(5));
			await api.LogoutAsync(token, bound.Token);
		}

		if (_deviceCode is null)
		{
			_api = null;
		}
	}
}
