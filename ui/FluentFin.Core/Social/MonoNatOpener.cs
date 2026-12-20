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
	private const string Description = "Nixie watch party";
	private const int LeaseSeconds = 7200;

	public async Task<bool> OpenAsync(int port, CancellationToken cancel)
	{
		var device = await FindAsync(cancel).ConfigureAwait(false);
		if (device is null)
		{
			return false;
		}

		try
		{
			await device.CreatePortMapAsync(new Mapping(Protocol.Tcp, port, port, LeaseSeconds, Description)).ConfigureAwait(false);
			return true;
		}
		catch (Exception ex) when (ex is MappingException or OperationCanceledException or System.Net.Sockets.SocketException or TimeoutException)
		{
			return false;
		}
	}

	public async Task<bool> CloseAsync(int port, CancellationToken cancel)
	{
		var device = await FindAsync(cancel).ConfigureAwait(false);
		if (device is null)
		{
			return false;
		}

		try
		{
			await device.DeletePortMapAsync(new Mapping(Protocol.Tcp, port, port)).ConfigureAwait(false);
			return true;
		}
		catch (MappingException)
		{
			return true; // not there: as good as removed
		}
		catch (Exception ex) when (ex is OperationCanceledException or System.Net.Sockets.SocketException or TimeoutException)
		{
			return false;
		}
	}

	private static async Task<INatDevice?> FindAsync(CancellationToken cancel)
	{
		var found = new TaskCompletionSource<INatDevice>(TaskCreationOptions.RunContinuationsAsynchronously);
		void OnFound(object? sender, DeviceEventArgs e) => found.TrySetResult(e.Device);
		NatUtility.DeviceFound += OnFound;
		try
		{
			NatUtility.StartDiscovery(NatProtocol.Upnp, NatProtocol.Pmp);
			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
			timeout.CancelAfter(FindFor);
			using (timeout.Token.Register(() => found.TrySetCanceled()))
			{
				return await found.Task.ConfigureAwait(false);
			}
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
}
