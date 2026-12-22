using Mono.Nat;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.19 (social, Watch together, Beta): <see cref="IPortOpener"/> over Mono.Nat (MIT): UPnP and NAT-PMP on the local network, asking the
/// router (and only the router) to forward one TCP port. Nothing leaves the local network. A router that does not answer in a few
/// seconds is a plain "no".
/// </summary>
public sealed class MonoNatOpener : IPortOpener
{
	public static readonly TimeSpan FindFor = TimeSpan.FromSeconds(6);

	/// <summary>After the first device answers, how long to wait for the router itself (a second box or a stranger's UPnP answer may come first).</summary>
	private static readonly TimeSpan GatewayGrace = TimeSpan.FromMilliseconds(1500);

	private const string Description = "Nixie watch party";
	private const int LeaseSeconds = 7200;

	/// <summary>Mono.Nat's discovery is process-wide (one event, one start and stop): one search at a time, or one search stops another's.</summary>
	private static readonly SemaphoreSlim OneAtATime = new(1, 1);

	public async Task<int?> OpenAsync(int port, int outside, CancellationToken cancel)
	{
		try
		{
			await OneAtATime.WaitAsync(cancel).ConfigureAwait(false);
			try
			{
				var device = await FindAsync(cancel).ConfigureAwait(false);
				if (device is null)
				{
					return null;
				}

				// NAT-PMP may give another outside port than the one asked for (RFC 6886, 3.3); UPnP gives that one or refuses
				var given = await device.CreatePortMapAsync(new Mapping(Protocol.Tcp, port, outside, LeaseSeconds, Description)).ConfigureAwait(false);
				return given.PublicPort is > 0 and <= 65535 ? given.PublicPort : outside;
			}
			finally
			{
				OneAtATime.Release();
			}
		}
		catch (Exception)
		{
			return null; // a refusal, a timeout, a network fault, a library fault: all "the router didn't"
		}
	}

	public async Task<bool> CloseAsync(int port, int outside, CancellationToken cancel)
	{
		try
		{
			await OneAtATime.WaitAsync(cancel).ConfigureAwait(false);
			try
			{
				var device = await FindAsync(cancel).ConfigureAwait(false);
				if (device is null)
				{
					return false;
				}

				try
				{
					await device.DeletePortMapAsync(new Mapping(Protocol.Tcp, port, outside)).ConfigureAwait(false);
				}
				catch (MappingException)
				{
					// not there: as good as removed
				}

				return true;
			}
			finally
			{
				OneAtATime.Release();
			}
		}
		catch (Exception)
		{
			return false;
		}
	}

	/// <summary>The router: of the devices that answer, the one at this PC's default gateway, else the first.</summary>
	private static async Task<INatDevice?> FindAsync(CancellationToken cancel)
	{
		var devices = new List<INatDevice>();
		var first = new TaskCompletionSource<INatDevice>(TaskCreationOptions.RunContinuationsAsynchronously);
		void OnFound(object? sender, DeviceEventArgs e)
		{
			lock (devices)
			{
				devices.Add(e.Device);
			}

			first.TrySetResult(e.Device);
		}

		NatUtility.DeviceFound += OnFound;
		try
		{
			NatUtility.StartDiscovery(NatProtocol.Upnp, NatProtocol.Pmp);
			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
			timeout.CancelAfter(FindFor);
			using (timeout.Token.Register(() => first.TrySetCanceled()))
			{
				await first.Task.ConfigureAwait(false);
			}

			var gateways = DefaultGateways();
			var until = DateTime.UtcNow + GatewayGrace;
			while (DateTime.UtcNow < until && !Snapshot(devices).Any(d => gateways.Contains(d.DeviceEndpoint.Address)))
			{
				await Task.Delay(100, cancel).ConfigureAwait(false);
			}

			var found = Snapshot(devices);
			return found.FirstOrDefault(d => gateways.Contains(d.DeviceEndpoint.Address)) ?? found.FirstOrDefault();
		}
		catch (OperationCanceledException)
		{
			return null;
		}
		finally
		{
			NatUtility.DeviceFound -= OnFound;
			NatUtility.StopDiscovery();
		}
	}

	private static List<INatDevice> Snapshot(List<INatDevice> devices)
	{
		lock (devices)
		{
			return [.. devices];
		}
	}

	private static HashSet<System.Net.IPAddress> DefaultGateways()
	{
		try
		{
			return [.. System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
				.Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
				.SelectMany(n => n.GetIPProperties().GatewayAddresses).Select(g => g.Address)];
		}
		catch (System.Net.NetworkInformation.NetworkInformationException)
		{
			return [];
		}
	}
}
