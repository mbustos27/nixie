using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;

namespace FluentFin.Core.Social.Punch;

/// <summary>
/// Nixie 1.20 (hole punching): Settings > Other devices > Direct link (advanced). One switch, off; one plain line that says a STUN server sees this PC's
/// IP; the list of STUN servers (pre-filled, editable); "Test my connection". Nothing contacts a STUN server while the switch is off, and turning it off
/// stops a test and a direct link that is still being made.
/// </summary>
public sealed partial class DirectLinkSettingsViewModel : ObservableObject
{
	public const string PrivacyLine = "Direct link asks a public STUN server for your public address, so that server sees your IP. An invite, or your answer to one, also lists this PC's network addresses for your friend. Nothing else is sent. Off by default.";

	/// <summary>For the page's x:Bind (a constant is not reachable from it).</summary>
	public string PrivacyLineText => PrivacyLine;

	private readonly ILocalSettingsService _settings;
	private readonly PunchService _service;
	private readonly WatchTogetherSession? _session;
	private CancellationTokenSource? _test;

	public DirectLinkSettingsViewModel(ILocalSettingsService settings, PunchService service, WatchTogetherSession? session = null)
	{
		_settings = settings;
		_service = service;
		_session = session;
	}

	public bool Enabled
	{
		get => _settings.ReadSetting(SettingKeys.DirectLink);
		set
		{
			if (Enabled == value)
			{
				return;
			}

			_settings.SaveSetting(SettingKeys.DirectLink, value);
			if (!value)
			{
				_test?.Cancel(); // an address lookup in flight stops with the switch
				_session?.DirectLinkTurnedOff();
				Result = "";
				Testing = false;
			}

			OnPropertyChanged();
			TestCommand.NotifyCanExecuteChanged();
		}
	}

	/// <summary>One server per line.</summary>
	public string Servers
	{
		get => _settings.ReadSetting(SettingKeys.StunServers);
		set
		{
			var clean = (value ?? "").Replace("\r\n", "\n").Trim();
			if (clean != Servers)
			{
				_settings.SaveSetting(SettingKeys.StunServers, clean);
				OnPropertyChanged();
				OnPropertyChanged(nameof(ServersNote));
			}
		}
	}

	/// <summary>What is wrong with the list, in words ("Left out: …", or that no server is left); empty when it is fine.</summary>
	public string ServersNote
	{
		get
		{
			var (good, skipped) = StunServers.Parse(Servers);
			if (good.Count == 0)
			{
				return "No STUN server is set. Add one, or restore the defaults.";
			}

			return skipped.Count == 0 ? "" : $"Left out: {string.Join(", ", skipped)}. Use a host name or address, one per line, at most {StunServers.Max}.";
		}
	}

	[ObservableProperty]
	public partial string Result { get; set; } = "";

	[ObservableProperty]
	public partial bool Testing { get; set; }

	public bool HasResult => Result.Length > 0;

	partial void OnResultChanged(string value) => OnPropertyChanged(nameof(HasResult));

	partial void OnTestingChanged(bool value) => TestCommand.NotifyCanExecuteChanged();

	private bool CanTest() => Enabled && !Testing;

	[RelayCommand(CanExecute = nameof(CanTest))]
	private async Task Test()
	{
		var run = new CancellationTokenSource();
		_test = run;
		Testing = true;
		Result = "Testing…";
		try
		{
			var report = await NatCheck.RunAsync(_service, run.Token); // back on the screen's thread: the result is bound to the page
			if (!run.IsCancellationRequested && Enabled)
			{
				Result = report.Text;
			}
		}
		catch (Exception)
		{
			if (!run.IsCancellationRequested)
			{
				Result = "The test couldn't run. Check that this PC is online, then test again.";
			}
		}
		finally
		{
			if (ReferenceEquals(_test, run))
			{
				_test = null;
				Testing = false;
			}
		}
	}

	[RelayCommand]
	private void RestoreDefaults()
	{
		Servers = StunServers.Default;
		OnPropertyChanged(nameof(Servers));
	}
}
