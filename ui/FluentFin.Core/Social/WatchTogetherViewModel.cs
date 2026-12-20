using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.19 (social, Watch together, Beta): the invite screen. Make an invite and copy it, or paste a friend's to join; one line says who
/// is in and how far apart the players are; Leave ends it. Closing the screen leaves the party running (the player carries on with it);
/// Leave, a server switch, standby and closing Nixie end it.
/// </summary>
public sealed partial class WatchTogetherViewModel : ObservableObject, IDisposable
{
	public const int DefaultPort = 47820;
	public const string Title = "Watch together (Beta)";
	public const string MenuDetail = "Watch in step with a friend, over a private link";

	/// <summary>Set by the app: opens the invite screen. Null in a test host or a plugin with no window.</summary>
	public static Func<Task>? ShowScreen { get; set; }

	private readonly WatchTogetherSession _session;
	private readonly SocialStore _store;

	public WatchTogetherViewModel(WatchTogetherSession session, SocialStore store)
	{
		_session = session;
		_store = store;
		Address = LocalAddress() ?? "";
		Port = DefaultPort.ToString();
		_session.Changed += OnChanged;
	}

	/// <summary>Set by the screen: runs a change on its thread (the party's events come from a socket's).</summary>
	public Action<Action>? Post { get; set; }

	[ObservableProperty]
	public partial string Address { get; set; }

	[ObservableProperty]
	public partial string Port { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanJoin))]
	public partial string JoinText { get; set; } = "";

	/// <summary>A refusal in words (a bad address, a port in use, an invite that isn't one), shown under the buttons.</summary>
	[ObservableProperty]
	public partial string Notice { get; set; } = "";

	public string Status => _session.IsActive ? _session.Status : _session.Status.Length > 0 ? _session.Status : "Not watching with anyone.";

	public bool HasNotice => Notice.Length > 0;

	partial void OnNoticeChanged(string value) => OnPropertyChanged(nameof(HasNotice));

	public bool IsActive => _session.IsActive;

	public bool IsHost => _session.Role == WatchRole.Host;

	public bool CanStart => !_session.IsActive;

	public bool CanJoin => !_session.IsActive && !string.IsNullOrWhiteSpace(JoinText);

	public string InviteCode => _session.InviteCode ?? "";

	public bool HasInvite => _session.InviteCode is not null;

	private void OnChanged()
	{
		if (Post is { } post)
		{
			post(Refresh);
		}
		else
		{
			Refresh();
		}
	}

	private void Refresh()
	{
		OnPropertyChanged(nameof(Status));
		OnPropertyChanged(nameof(IsActive));
		OnPropertyChanged(nameof(IsHost));
		OnPropertyChanged(nameof(CanStart));
		OnPropertyChanged(nameof(CanJoin));
		OnPropertyChanged(nameof(InviteCode));
		OnPropertyChanged(nameof(HasInvite));
	}

	[RelayCommand]
	private void CreateInvite()
	{
		Notice = "";
		var address = Address?.Trim();
		if (!WatchInvite.ValidHost(address))
		{
			Notice = "Type the address your friend should connect to: your IP address or name.";
			return;
		}

		if (!int.TryParse(Port?.Trim(), out var port) || port is < 1024 or > 65535)
		{
			Notice = "Use a port from 1024 to 65535.";
			return;
		}

		try
		{
			using var me = _store.Identity(FriendsViewModel.DefaultName);
			_session.Host(address!, port, me.Name, signer: me); // signed with the friend key: a friend who added this person sees who made the invite
		}
		catch (SocketException)
		{
			Notice = $"Port {port} is in use. Try another one.";
		}

		Refresh();
		if (_session.IsActive)
		{
			_ = OpenRouterPortAsync(port);
		}
	}

	/// <summary>Settings' optional router port: asked only when it is on; the answer is said, a refusal with what to do instead.</summary>
	internal async Task OpenRouterPortAsync(int port)
	{
		if (PortOpening.Current is not { } opening)
		{
			return;
		}

		var result = await opening.OpenAsync(port).ConfigureAwait(false);
		var text = result switch
		{
			true => $"Port {port} is open on the router.",
			false => "The router didn't open the port. Open it on the router yourself, or use a VPN with your friend.",
			null => "",
		};
		if (!_session.IsActive)
		{
			opening.CloseInBackground(); // the party ended while the router was being asked: do not leave the port open
			return;
		}

		if (text.Length > 0)
		{
			Notice = text;
		}
	}

	[RelayCommand]
	private async Task Join()
	{
		Notice = "";
		using var me = _store.Identity(FriendsViewModel.DefaultName);
		var error = await _session.JoinAsync(JoinText.Trim(), me.Name, myFriends: _store.Friends());
		Notice = error ?? "";
		Refresh();
	}

	[RelayCommand]
	private void Leave()
	{
		_session.Leave(null);
		Notice = "";
		Refresh();
	}

	/// <summary>This PC's first usable local address (the one a friend on the same network or VPN would reach), or null.</summary>
	public static string? LocalAddress()
	{
		try
		{
			return NetworkInterface.GetAllNetworkInterfaces()
				.Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
				.SelectMany(n => n.GetIPProperties().UnicastAddresses)
				.Select(a => a.Address)
				.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !a.ToString().StartsWith("169.254", StringComparison.Ordinal))
				?.ToString();
		}
		catch (NetworkInformationException)
		{
			return null;
		}
	}

	public void Dispose() => _session.Changed -= OnChanged;
}
