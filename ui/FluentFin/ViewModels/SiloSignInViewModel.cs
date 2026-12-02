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
/// </summary>
public partial class SiloSignInViewModel(IJellyfinAuthenticationService authentication, ILogger<SiloSignInViewModel>? logger = null) : ObservableObject
{
	public const string LayerOff = "This Silo server has its Jellyfin layer turned off, so Nixie can't sign in to it. Only the server's owner can turn it on.";

	public const string NoAddress = "Silo didn't give an address that answers as a Jellyfin server. If you know the server's Jellyfin address, enter it here.";

	public const string WrongPassword = "Wrong username or password. Check both (the password is case-sensitive) and try again, or use a code instead.";

	public const string WrongPin = "That PIN isn't right. Check it and try again.";

	public const string CodeExpired = "The code expired. Use a code again to get a new one.";

	public const string CodeDenied = "The sign-in was declined on the other device. Use a code again to start over.";

	public const string QuickConnectFailed = "Nixie couldn't sign in through this Silo server's Jellyfin layer. Try again; if it keeps happening, the app's log has the details.";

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

	/// <summary>Held only while the page is open: sent to Silo, and to the Jellyfin layer when Quick Connect can't be used; never saved or logged.</summary>
	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(SignInCommand))]
	public partial string Password { get; set; } = "";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsIdle), nameof(ShowForm))]
	[NotifyCanExecuteChangedFor(nameof(SignInCommand), nameof(UseCodeCommand), nameof(ContinueCommand), nameof(UseAddressCommand), nameof(AcceptAddressCommand), nameof(DeclineAddressCommand))]
	public partial bool IsBusy { get; set; }

	public bool IsIdle => !IsBusy;

	[ObservableProperty]
	public partial string StatusText { get; set; } = "";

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

	/// <summary>Silo's Jellyfin address was missing or didn't answer: the page asks for it.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ShowForm))]
	public partial bool NeedsJellyfinAddress { get; set; }

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(UseAddressCommand))]
	public partial string JellyfinAddress { get; set; } = "";

	/// <summary>The name and password boxes (and Use a code) are showing: no code, profile choice or address step is in the way.</summary>
	public bool ShowForm => IsIdle && !ShowCode && !ChoosingProfile && !NeedsJellyfinAddress && !ConfirmingAddress;

	/// <summary>
	/// Silo named a Jellyfin address that is not the one typed (another host, or a plain-http one for an https address): the page shows it
	/// and asks before anything is checked, signed in or saved there. The password goes to no address the user didn't accept.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ShowForm), nameof(ConfirmText))]
	public partial bool ConfirmingAddress { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ConfirmText))]
	public partial string PendingAddress { get; set; } = "";

	public string ConfirmText => $"Silo says its Jellyfin address is {PendingAddress}, which isn't the address you typed. Nixie would sign in there with this Silo account. Use it?";

	// ---- seams (tests) ----
	internal Func<string, SiloApi> CreateApi { get; set; } = address => new SiloApi(SharedHttp, address);

	internal Func<string, CancellationToken, Task<(PublicSystemInfo? Info, string? Error)>> PublicInfo { get; set; } = JellyfinAuthenticationService.GetPublicInfo;

	/// <summary>The server for the Jellyfin address, not saved yet (it is saved by <see cref="CommitServer"/> once a sign-in worked).</summary>
	internal Func<string, PublicSystemInfo, SavedServer> BuildServer { get; set; } = (_, _) => throw new InvalidOperationException("no server list");

	/// <summary>Saves the server that was signed in to, with the Silo address it came from.</summary>
	internal Action<SavedServer, string> CommitServer { get; set; } = (_, _) => throw new InvalidOperationException("no server list");

	internal Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

	internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

	internal TimeSpan CheckTimeout { get; set; } = TimeSpan.FromSeconds(10);

	internal int QuickConnectChecks { get; set; } = 30;

	/// <summary>The longest any wait goes on for, whatever Silo asks (Retry-After, poll_after).</summary>
	internal static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(60);

	internal static TimeSpan Clamp(TimeSpan wait) => wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > LongestWait ? LongestWait : wait;

	/// <summary>The one request that tells Silo's own address: <c>GET /api/v2/system/info</c> (see <see cref="SiloApi.DetectAsync"/>).</summary>
	internal static async Task<bool> Detect(string address, CancellationToken ct) => await new SiloApi(SharedHttp, address).DetectAsync(ct) is not null;

	private static readonly HttpClient SharedHttp = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(8), AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };

	/// <summary>A step has a new first control: the page puts the keyboard there ("username", "profile", "code", "address", "confirm").</summary>
	public event EventHandler<string>? FocusRequested;

	private void Focus(string target) => FocusRequested?.Invoke(this, target);

	// ---- the handoff's state: ended with it ----
	private SiloApi? _api;
	private string? _token;
	private string? _profileId;
	private string? _profileToken;
	private string? _profileName;
	private string? _wantedProfile; // 1.9.1 leftovers: the profile typed after a # in the name ("name#profile"), asked for once the profiles are known
	private SiloConnectInfo? _info;
	private string? _password;
	private string? _pin;
	private string? _deviceCode;
	private string _siloUrl = "";
	private CancellationTokenSource? _running;

	/// <summary>The address Silo may be signed in at without asking: the typed one's host, with the same scheme (or http upgraded to https).</summary>
	internal enum AddressVerdict { Unusable, Silent, Ask }

	internal static AddressVerdict Judge(string siloUrl, string publicUrl)
	{
		if (!Uri.TryCreate(publicUrl, UriKind.Absolute, out var given) || given.Scheme is not ("http" or "https") || given.UserInfo.Length > 0 || given.Host.Length == 0)
		{
			return AddressVerdict.Unusable;
		}

		if (!Uri.TryCreate(siloUrl, UriKind.Absolute, out var typed))
		{
			return AddressVerdict.Ask;
		}

		var scheme = given.Scheme == typed.Scheme || (typed.Scheme == "http" && given.Scheme == "https");
		return scheme && string.Equals(given.Host, typed.Host, StringComparison.OrdinalIgnoreCase) ? AddressVerdict.Silent : AddressVerdict.Ask;
	}

	/// <summary>Opens the sign-in for Silo's own address (<paramref name="siloAddress"/> answered /api/v2/system/info, or said so in its page).</summary>
	public void Begin(string siloAddress)
	{
		_running?.Cancel();
		_ = EndEverythingAsync();
		_siloUrl = siloAddress.TrimEnd('/');
		SiloAddress = _siloUrl;
		Reset();
		IsOpen = true;
		logger?.LogInformation("[silo] sign-in opened for {Url}", BridgeRedaction.ServerForLog(_siloUrl));
		Focus("username");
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
		NeedsJellyfinAddress = false;
		ConfirmingAddress = false;
		PendingAddress = "";
		JellyfinAddress = "";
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
			SetStatus("Signing in to Silo…");
			var api = Api();
			var session = await api.LoginAsync(name, password, run.Token);
			if (run.Token.IsCancellationRequested)
			{
				await api.LogoutAsync(session.AccessToken); // left meanwhile: a token we know is never left signed in
				return;
			}

			_token = session.AccessToken;
			_password = password;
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
			SetStatus("Asking Silo for a code…");
			var api = Api();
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
					_profileId = string.IsNullOrEmpty(poll.ProfileId) ? null : poll.ProfileId;
					_profileToken = string.IsNullOrEmpty(poll.ProfileToken) ? null : poll.ProfileToken;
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
			await Handoff(ct);
			return;
		}

		SetStatus("Looking up the profiles…");
		var profiles = await Api().ProfilesAsync(_token!, ct);
		if (profiles.Count == 0)
		{
			await FailAsync(QuickConnectFailed);
			return;
		}

		if (profiles.Count == 1 && !profiles[0].HasPin)
		{
			_profileId = profiles[0].Id;
			_profileName = profiles[0].IsPrimary ? null : profiles[0].Name;
			await Handoff(ct);
			return;
		}

		var wanted = _wantedProfile is null ? null : profiles.FirstOrDefault(x => string.Equals(x.Name, _wantedProfile, StringComparison.OrdinalIgnoreCase));
		if (wanted is { HasPin: false })
		{
			// typed with the name: no question to ask
			_profileId = wanted.Id;
			_profileName = wanted.IsPrimary ? null : wanted.Name;
			await Handoff(ct);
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
				SetStatus("Checking the PIN…");
				pin = Pin;
				var proof = pin.Length == 0 ? null : await Api().VerifyPinAsync(_token!, profile.Id, pin, run.Token);
				if (proof is null)
				{
					await FailKeepProfileAsync(WrongPin);
					return;
				}

				_profileToken = proof.Length > 0 ? proof : null;
			}

			verified = true;
			_pin = pin; // set, not appended to: a second Continue never makes "password#pin#pin"
			_profileId = profile.Id;
			_profileName = profile.IsPrimary ? null : profile.Name;
			ChoosingProfile = false;
			await Handoff(run.Token);
		}
		catch (SiloException ex) when (!verified)
		{
			await FailKeepProfileAsync(Describe(ex), ex); // the PIN check itself failed (the network, a pause): the choice stays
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

	/// <summary>Asks where the Jellyfin layer is, and what to do with the address it names.</summary>
	private async Task Handoff(CancellationToken ct)
	{
		SetStatus("Asking Silo where its Jellyfin address is…");
		_info = await Api().ConnectInfoAsync(_token!, ct);
		if (!_info.Enabled)
		{
			logger?.LogWarning("[silo] the Jellyfin layer is turned off");
			await FailAsync(LayerOff);
			return;
		}

		switch (Judge(_siloUrl, _info.PublicUrl))
		{
			case AddressVerdict.Silent:
				await CheckAndSignIn(_info.PublicUrl, ct);
				return;
			case AddressVerdict.Ask:
				logger?.LogInformation("[silo] public_url is another address than the typed one; asking");
				PendingAddress = _info.PublicUrl.TrimEnd('/');
				StatusText = "";
				ConfirmingAddress = true;
				Focus("confirm");
				return;
			default:
				logger?.LogWarning("[silo] public_url is missing or not a plain http(s) address");
				FailAsk(NoAddress);
				return;
		}
	}

	private bool CanDecide() => IsIdle && ConfirmingAddress;

	[RelayCommand(CanExecute = nameof(CanDecide))]
	private async Task AcceptAddress()
	{
		var run = Start();
		try
		{
			var address = PendingAddress;
			ConfirmingAddress = false;
			await CheckAndSignIn(address, run.Token);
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

	[RelayCommand(CanExecute = nameof(CanDecide))]
	private void DeclineAddress()
	{
		ConfirmingAddress = false;
		NeedsJellyfinAddress = true;
		Focus("address");
	}

	/// <summary>The one GET of /System/Info/Public at an address the user accepted (or the typed host's own), then the sign-in there.</summary>
	private async Task CheckAndSignIn(string url, CancellationToken ct)
	{
		if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
		{
			SetStatus($"Checking {uri.Authority}…");
		}

		if (await CheckJellyfin(url, ct) is { } found)
		{
			await SignInThere(found.Url, found.Info, ct);
			return;
		}

		FailAsk(NoAddress);
	}

	private bool CanUseAddress() => IsIdle && NeedsJellyfinAddress && JellyfinAddress.Trim().Length > 0;

	[RelayCommand(CanExecute = nameof(CanUseAddress))]
	private async Task UseAddress()
	{
		var run = Start();
		try
		{
			var text = JellyfinAddress.Trim();
			if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0)
			{
				FailAsk($"“{text}” is not a full address. Start it with http:// or https://, for example https://jellyfin.example.com:8920.");
				return;
			}

			SetStatus($"Checking {uri.Authority}…");
			if (await CheckJellyfin(text, run.Token) is { } found)
			{
				NeedsJellyfinAddress = false; // typed by the user: accepted
				await SignInThere(found.Url, found.Info, run.Token);
				return;
			}

			FailAsk($"{uri.Authority} didn't answer as a Jellyfin server. Check the address and port, then try again.");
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

	/// <summary>The one GET of /System/Info/Public at an address: its info when it answers as Jellyfin, null otherwise (the address is only a hint).</summary>
	private async Task<(string Url, PublicSystemInfo Info)?> CheckJellyfin(string url, CancellationToken ct)
	{
		using var bound = CancellationTokenSource.CreateLinkedTokenSource(ct);
		bound.CancelAfter(CheckTimeout);
		try
		{
			var (info, _) = await PublicInfo(url.TrimEnd('/'), bound.Token);
			return info is { Id.Length: > 0 } ? (url.TrimEnd('/'), info) : null;
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			return null;
		}
	}

	/// <summary>Signs in on the Jellyfin address: Quick Connect approved with the native session, else the password when Silo says it works there. The server is saved only once one worked.</summary>
	private async Task SignInThere(string jellyfinUrl, PublicSystemInfo info, CancellationToken ct)
	{
		var server = BuildServer(jellyfinUrl, info);
		SetStatus("Signing in through Silo's Jellyfin address…");
		var clock = System.Diagnostics.Stopwatch.StartNew();
		var (api, token, profileId, profileToken) = (Api(), _token!, _profileId!, _profileToken); // the session may be ended meanwhile (Cancel, leaving)
		try
		{
			var code = await authentication.GetQuickConnectCode(server);
			if (code?.Code is { Length: > 0 } digits && code.Secret is { Length: > 0 })
			{
				ct.ThrowIfCancellationRequested();
				await api.ApproveHandoffAsync(token, profileId, profileToken, digits, ct);
				for (var check = 0; check < QuickConnectChecks; check++)
				{
					QuickConnectResult? state;
					try
					{
						state = await authentication.CheckQuickConnectStatus(server, code);
					}
					catch (QuickConnectGoneException)
					{
						break;
					}
					catch (QuickConnectBusyException busy)
					{
						await Delay(Clamp(busy.RetryAfter), ct);
						continue;
					}

					if (state?.Authenticated == true)
					{
						ct.ThrowIfCancellationRequested(); // the page was left: never open the shell from it
						if (await authentication.Authenticate(server, state, remember: false))
						{
							await Finished(server, clock);
							return;
						}

						break;
					}

					await Delay(TimeSpan.FromSeconds(1), ct);
				}
			}
		}
		catch (SiloException ex)
		{
			logger?.LogWarning("[silo] the handoff was refused ({Failure} {Status})", ex.Failure, ex.Status);
		}

		if (_info is { PasswordLoginAvailable: true } && _password is { Length: > 0 } password)
		{
			ct.ThrowIfCancellationRequested();
			var name = Username.Trim() + (_profileName is { Length: > 0 } p ? "#" + p : "");
			var layerPassword = _pin is { Length: > 0 } pin ? password + "#" + pin : password;
			var error = await authentication.Authenticate(server, name, layerPassword, remember: false);
			if (error is null)
			{
				await Finished(server, clock);
				return;
			}

			logger?.LogWarning("[silo] the password sign-in on the Jellyfin address failed");
			await FailAsync(error);
			return;
		}

		logger?.LogWarning("[silo] Quick Connect on the Jellyfin address did not sign in");
		await FailAsync(QuickConnectFailed);
	}

	private async Task Finished(SavedServer server, System.Diagnostics.Stopwatch clock)
	{
		CommitServer(server, _siloUrl);
		logger?.LogInformation("[silo] signed in through the Jellyfin address in {Ms} ms", clock.ElapsedMilliseconds);
		await EndSessionAsync();
		Close();
	}

	[RelayCommand]
	private Task Cancel() => LeaveAsync();

	/// <summary>
	/// Cancel, and the page being left: whatever is running stops, a device code is withdrawn (cancelDeviceLogin), the native session
	/// is ended (logout), and the panel closes with nothing typed left. Safe to call again.
	/// </summary>
	public async Task LeaveAsync()
	{
		_running?.Cancel();
		await EndEverythingAsync();
		Close();
		Reset();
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
		ConfirmingAddress = false;
		NeedsJellyfinAddress = false;
		await EndEverythingAsync();
		Focus("username");
	}

	private Task FailAsync(SiloException ex)
	{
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

	/// <summary>The Jellyfin address is missing or didn't answer: the session waits for the address the user types.</summary>
	private void FailAsk(string message)
	{
		ErrorMessage = message;
		StatusText = "";
		NeedsJellyfinAddress = true;
		Focus("address");
	}

	/// <summary>The words for a refusal from Silo's own API.</summary>
	internal static string Describe(SiloException ex) => ex.Failure switch
	{
		SiloFailure.Refused => WrongPassword,
		SiloFailure.Busy => JellyfinAuthenticationService.TooManyRequests(ex.RetryAfter),
		SiloFailure.Unreachable => "Can't reach this Silo server. Check that this PC can reach it (VPN, firewall), then try again.",
		SiloFailure.Malformed => "Silo's answer wasn't what Nixie expected. Try again; if it keeps happening, the app's log has the details.",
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
		_token = _profileId = _profileToken = _profileName = _wantedProfile = _pin = _password = null;
		_info = null;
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
