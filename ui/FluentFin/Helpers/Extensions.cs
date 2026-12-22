using System.Net;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.WinUI.Helpers;
using FluentFin.Core.Settings;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Helpers;

public static class FrameExtensions
{
	public static object? GetPageViewModel(this Frame frame) => frame?.Content?.GetType().GetProperty("ViewModel")?.GetValue(frame.Content, null);
}


public static class SavedServerExtensions
{
	public static string GetServerUrl(this SavedServer? server)
	{
		if (server is null)
		{
			return "";
		}

		// 1.21.1 (S3, S4): the rule is Core's (ServerAddressChoice: the address that answered on this network first, then local
		// with no internet or on the server's own network, else public; never an empty one while the other is filled)
		var connection = NetworkHelper.Instance.ConnectionInformation;
		var internet = connection.IsInternetAvailable;
		IReadOnlyList<string> networkNames = [.. connection.NetworkNames];
		return FluentFin.Core.ServerAddressChoice.Pick(server.LocalUrl, server.PublicUrl, internet, networkNames, server.LocalNetworkNames,
			FluentFin.Core.ServerAddressChoice.AnsweredFor(server.Id, internet, networkNames));
	}

	/// <summary>
	/// 1.21.1 (S3): <paramref name="url"/> just answered for this server: this run uses it on this network (kept in memory only).
	/// Never throws: with the network's facts unreadable, nothing is noted and the rule decides as before.
	/// </summary>
	public static void NoteAnswered(this SavedServer? server, string url)
	{
		try
		{
			var connection = NetworkHelper.Instance.ConnectionInformation;
			FluentFin.Core.ServerAddressChoice.NoteAnswered(server?.Id, url, connection.IsInternetAvailable, [.. connection.NetworkNames]);
		}
		catch (Exception)
		{
		}
	}

	public static bool IsLocalUrl(this string url)
	{
		Uri uri = new(url);
		var addresses = Dns.GetHostAddresses(uri.Host);
		foreach (var address in addresses)
		{
			if (IsLocalIpAddress(address))
			{
				return true;
			}
		}
		return false;
	}

	public static bool IsLocalIpAddress(IPAddress ipAddress)
	{
		byte[] bytes = ipAddress.GetAddressBytes();
		// Check for local IP ranges (e.g., 192.168.x.x, 10.x.x.x, 172.16.x.x - 172.31.x.x)
		return (bytes[0] == 10) || (bytes[0] == 172 && (bytes[1] >= 16 && bytes[1] <= 31)) || (bytes[0] == 192 && bytes[1] == 168);
	}
}