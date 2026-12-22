using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core
{
	/// <summary>
	/// Nixie 1.11 (silo, S0): which API a sign-in talks to. <see cref="Jellyfin"/>: a Jellyfin server, or Silo's Jellyfin-compatible layer
	/// (every sign-in before 1.11, and what an old saved sign-in reads as). <see cref="Silo"/>: Silo's own API (<c>/api/v2</c>), with no
	/// Jellyfin-layer request at all (docs\SILO-NATIVE.md). Saved with the sign-in (<see cref="SavedUser.Kind"/>), as a name.
	/// </summary>
	[System.Text.Json.Serialization.JsonConverter(typeof(ServerSessionKindConverter))]
	public enum ServerSessionKind
	{
		Jellyfin = 0,
		Silo = 1,
	}

	/// <summary>
	/// 1.11 (S0): <see cref="ServerSessionKind"/> as its name ("Jellyfin", "Silo"). A missing value, a number or a name this version doesn't
	/// know (a later Nixie's) reads as <see cref="ServerSessionKind.Jellyfin"/>, so one odd entry never makes the whole server list unreadable.
	/// </summary>
	public sealed class ServerSessionKindConverter : System.Text.Json.Serialization.JsonConverter<ServerSessionKind>
	{
		public override ServerSessionKind Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
		{
			if (reader.TokenType is System.Text.Json.JsonTokenType.StartObject or System.Text.Json.JsonTokenType.StartArray)
			{
				reader.Skip(); // the review's Minor 5: an object or a list is read past whole, so the rest of the setting still reads
				return ServerSessionKind.Jellyfin;
			}

			return reader.TokenType == System.Text.Json.JsonTokenType.String && string.Equals(reader.GetString(), nameof(ServerSessionKind.Silo), StringComparison.OrdinalIgnoreCase)
				? ServerSessionKind.Silo
				: ServerSessionKind.Jellyfin;
		}

		public override void Write(System.Text.Json.Utf8JsonWriter writer, ServerSessionKind value, System.Text.Json.JsonSerializerOptions options) =>
			writer.WriteStringValue(value == ServerSessionKind.Silo ? nameof(ServerSessionKind.Silo) : nameof(ServerSessionKind.Jellyfin));
	}

#nullable disable
	public static class SessionInfo
	{
		/// <summary>
		/// Nixie 1.11 (silo, S0): the kind of the sign-in in use (or being made): the sign-in sets it before <c>IJellyfinClient.Initialize</c>,
		/// which routes by it (<see cref="Services.ServerClient"/>), and the image URLs follow it (<see cref="ServerImages"/>). Jellyfin until a
		/// native Silo sign-in (S1) says otherwise.
		/// </summary>
		public static ServerSessionKind Kind
		{
			get => s_scopedKind.Value is { } scoped ? scoped.Value : s_kind;
			set
			{
				if (s_scopedKind.Value is { } scoped)
				{
					scoped.Value = value;
				}
				else
				{
					s_kind = value;
				}
			}
		}

		private static ServerSessionKind s_kind;

		// tests: a kind of their own flow's (and what it calls), so a test of the Silo path never turns the app's URLs to Silo's under a test
		// running beside it
		private static readonly AsyncLocal<System.Runtime.CompilerServices.StrongBox<ServerSessionKind>> s_scopedKind = new();

		/// <summary>Tests: <see cref="Kind"/> is <paramref name="kind"/> for this flow only (sets included) until the scope is disposed.</summary>
		internal static IDisposable KindForTests(ServerSessionKind kind)
		{
			var before = s_scopedKind.Value;
			s_scopedKind.Value = new(kind);
			return new Restore(() => s_scopedKind.Value = before);
		}

		private sealed class Restore(Action restore) : IDisposable
		{
			public void Dispose() => restore();
		}

		public static string ServerId { get; set; }
		// fluentfin-mpv: the signed-in server's saved name, for messages ("Couldn't load Home from <name>"); null = not known
		public static string ServerName { get; set; }
		public static string BaseUrl { get; set; }
		public static UserDto CurrentUser { get; set; }
		/// <summary>The server sent the signed-in user's policy anew (Jellyfin 12, when it is changed): the parental control in it.</summary>
		public static event Action PolicyChanged;

		internal static void SetPolicy(Guid user, UserPolicy policy)
		{
			if (CurrentUser is { } me && me.Id == user)
			{
				me.Policy = policy;
				PolicyChanged?.Invoke();
			}
		}

		public static SavedUser CurrentUserCrendentials { get; set; }
		public static List<PluginInfo> Plugins { get; set; }
		public static string AccessToken { get; set; }
		public static string SessionId { get; set; }
		public static string RemoteSessionId { get; set; }
		public static Guid? GroupId { get; set; }

		// the identity FluentFin authenticates with; the mpv backend reuses it so the server sees one session
		public static string DeviceId { get; set; }
		public static string DeviceName { get; set; }
		public static string ClientName { get; set; }
		public static string ClientVersion { get; set; }

		public static bool CanEditMediaSegments() => CurrentUser?.Policy?.IsAdministrator == true &&
													 Plugins.FirstOrDefault(x => x.Name == "MediaSegments API") is { } &&
													 Plugins.FirstOrDefault(x => x.Name == "Intro Skipper") is { };

		public static bool HasPlaybackReporting() => CurrentUser?.Policy?.IsAdministrator == true &&
													 Plugins.FirstOrDefault(x => x.Name == "Playback Reporting") is { };
	}
#nullable restore
}
