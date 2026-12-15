using System.Text;
using System.Text.RegularExpressions;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.15 (report, R2): "Save a log for this report". The recent lines of Nixie's own log (and the playback backend's), anonymised the
/// way the TV's Diagnostics does it (<c>NamesScrub</c> and <c>NetworkScrub</c>): the servers' addresses and names become
/// <c>server-1</c> and <c>server-1-name</c>, the signed-in names <c>user-1</c>, any other address <c>server-address</c> or <c>ip-address</c>, and
/// every token is masked (<see cref="BridgeRedaction"/>). The file is saved on this PC; the person drags it into the form. Nothing is sent.
/// </summary>
public sealed partial class ReportLogScrub
{
	/// <summary>Words of the app's, Jellyfin's or Windows' own that a name may equal: never replaced in free text (a host or name "media" would take every "media").</summary>
	private static readonly HashSet<string> s_ownWords = new(StringComparer.OrdinalIgnoreCase)
	{
		"nixie", "jellyfin", "silo", "media", "server", "user", "users", "admin", "administrator", "home", "player", "movies", "shows", "music",
		"localhost", "info", "error", "warn", "debug", "fatal", "windows", "system", "default", "guest", "test", "mpv", "null", "true", "false",
	};

	/// <summary>Public services the app itself calls: their host stays in a line, because it says what failed and names no one.</summary>
	private static readonly string[] s_publicHosts =
	[
		"github.com", "api.github.com", "githubusercontent.com", "themoviedb.org", "tmdb.org", "wikidata.org", "wikipedia.org", "trakt.tv",
		"haglund.dev", "theintrodb.org", "youtube.com", "youtube-nocookie.com", "microsoft.com", "jellyfin.org", "msftconnecttest.com", "digicert.com",
	];

	private readonly Dictionary<string, string> _hosts = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
	private readonly Regex? _hostsAnywhere;
	private readonly Regex? _namesAnywhere;
	private readonly Regex? _namesInFields;

	/// <param name="servers">Each saved server's addresses (any form: a URL or a bare host) and its display name.</param>
	/// <param name="users">Every user name (Nixie's saved sign-ins, the Windows user, this PC's name).</param>
	public ReportLogScrub(IEnumerable<(IEnumerable<string?> Addresses, string? Name)> servers, IEnumerable<string?> users)
	{
		var index = 0;
		foreach (var (addresses, name) in servers)
		{
			index++;
			var label = $"server-{index}";
			foreach (var address in addresses)
			{
				if (HostOf(address) is { } host)
				{
					_hosts.TryAdd(host, label);
				}
			}

			if (Usable(name))
			{
				_names.TryAdd(name!.Trim(), $"{label}-name");
			}
		}

		var user = 0;
		foreach (var name in users)
		{
			if (Usable(name) && !_names.ContainsKey(name!.Trim()))
			{
				user++;
				_names.Add(name.Trim(), $"user-{user}");
			}
		}

		var realHosts = _hosts.Keys.Where(h => !s_ownWords.Contains(h)).OrderByDescending(h => h.Length).Select(Regex.Escape).ToList();
		if (realHosts.Count > 0)
		{
			_hostsAnywhere = new Regex(@"(?<![\p{L}\p{N}.:-])(?:" + string.Join('|', realHosts) + @")(?![\p{L}\p{N}-]|\.[\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
		}

		var wholeWord = _names.Keys.Where(n => n.Length >= 4 && n.Any(char.IsLetter) && !s_ownWords.Contains(n)).OrderByDescending(n => n.Length).Select(Regex.Escape).ToList();
		if (wholeWord.Count > 0)
		{
			_namesAnywhere = new Regex(@"(?<![\p{L}\p{N}-])(?:" + string.Join('|', wholeWord) + @")(?![\p{L}\p{N}-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
		}

		var any = _names.Keys.OrderByDescending(n => n.Length).Select(Regex.Escape).ToList();
		if (any.Count > 0)
		{
			// a short name (a user "Bo", "10") only where a name stands: user=Bo, Name: Bo, "signed in as Bo"
			_namesInFields = new Regex(@"(?<pre>\b(?:user(?:name)?|name|userid|signed in as|sign-in for|as)\s*[=:]?\s*[""']?)(?<n>" + string.Join('|', any) + @")(?![\p{L}\p{N}-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
		}
	}

	/// <summary>A scrubber that knows no names: tokens, every address and this PC's account folder only.</summary>
	public static ReportLogScrub Empty { get; } = new([], []);

	/// <summary>One line, anonymised.</summary>
	public string Scrub(string? line)
	{
		if (string.IsNullOrEmpty(line))
		{
			return line ?? "";
		}

		var text = BridgeRedaction.RedactMpv(line);
		text = Url().Replace(text, m => ReplaceAuthority(m.Value));
		if (_hostsAnywhere is not null)
		{
			text = _hostsAnywhere.Replace(text, m => _hosts[m.Value.ToLowerInvariant()]);
		}

		text = Ipv4().Replace(text, "ip-address");
		text = Ipv6().Replace(text, "ip-address");
		text = Email().Replace(text, "email-address");
		// a host in no URL and in no saved server (a removed server, a Tailscale name, a share): a name ending in a real top-level
		// domain or a private one, unless it is a public service the app calls itself
		text = BareHost().Replace(text, m => IsPublicHost(m.Value.ToLowerInvariant()) ? m.Value : "server-address");
		text = UncHost().Replace(text, @"${pre}server-address");
		text = UserFolder().Replace(text, m => m.Groups["pre"].Value + "user");
		if (_namesAnywhere is not null)
		{
			text = _namesAnywhere.Replace(text, m => _names[m.Value]);
		}

		if (_namesInFields is not null)
		{
			text = _namesInFields.Replace(text, m => m.Groups["pre"].Value + _names[m.Groups["n"].Value]);
		}

		return text;
	}

	private string ReplaceAuthority(string url)
	{
		var schemeEnd = url.IndexOf("://", StringComparison.Ordinal) + 3;
		var end = url.IndexOfAny(['/', '?', '#', ' '], schemeEnd);
		var authority = end < 0 ? url[schemeEnd..] : url[schemeEnd..end];
		var host = authority[(authority.LastIndexOf('@') + 1)..];
		var colon = host.LastIndexOf(':');
		var hostOnly = (colon > 0 && !host.EndsWith(']') && host[(colon + 1)..].All(char.IsAsciiDigit) ? host[..colon] : host).ToLowerInvariant();
		string replacement;
		if (_hosts.TryGetValue(hostOnly, out var label) && !s_ownWords.Contains(hostOnly))
		{
			replacement = label;
		}
		else if (hostOnly == "localhost" || hostOnly == "127.0.0.1" || IsPublicHost(hostOnly))
		{
			// no user info even on a public host: a pasted user:password@
			replacement = host;
		}
		else
		{
			replacement = "server-address";
		}

		return url[..schemeEnd] + replacement + (end < 0 ? "" : url[end..]);
	}

	private static bool IsPublicHost(string host) => s_publicHosts.Any(p => host == p || host.EndsWith("." + p, StringComparison.Ordinal));

	private static string? HostOf(string? address)
	{
		if (string.IsNullOrWhiteSpace(address))
		{
			return null;
		}

		var text = address.Trim();
		var host = Uri.TryCreate(text, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host) && text.Contains("://") ? uri.Host : text.Split('/', ':')[0];
		return string.IsNullOrWhiteSpace(host) ? null : host.ToLowerInvariant();
	}

	private static bool Usable(string? name) => !string.IsNullOrWhiteSpace(name) && name.Trim().Length >= 2;

	[GeneratedRegex(@"[A-Za-z][A-Za-z0-9+.\-]*://[^\s""'<>)\]]+")]
	private static partial Regex Url();

	[GeneratedRegex(@"(?<![\d.])(?:25[0-5]|2[0-4]\d|1?\d?\d)(?:\.(?:25[0-5]|2[0-4]\d|1?\d?\d)){3}(?![\d])(?!\.\d)")]
	private static partial Regex Ipv4();

	// IPv6 written with "::" (fe80::1, ::1, 2001:db8::7) or in full (8 groups), not a time of day (10:04:05)
	[GeneratedRegex(@"(?<![\w:.])(?=[0-9a-fA-F:]*\d)(?:(?:[0-9a-fA-F]{1,4}:){7}[0-9a-fA-F]{1,4}|(?:[0-9a-fA-F]{1,4}:){0,6}[0-9a-fA-F]{0,4}::(?:[0-9a-fA-F]{1,4}:){0,6}[0-9a-fA-F]{0,4})(?![\w:])")]
	private static partial Regex Ipv6();

	[GeneratedRegex(@"(?<![\w.\\/@%-])(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+(?:ts\.net|local|lan|home|internal|localdomain|home\.arpa|com|net|org|io|tv|me|dev|app|xyz|cloud|co|us|uk|de|fr|nl|ca|eu|info|online|site|top|cc|ws|to)(?![\w-]|\.\w)", RegexOptions.IgnoreCase)]
	private static partial Regex BareHost();

	// \\NAS\share: the host of a UNC path
	[GeneratedRegex(@"(?<pre>(?<![\\\w])\\\\)[^\\/\s""'<>|:*?]+")]
	private static partial Regex UncHost();

	[GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+")]
	private static partial Regex Email();

	[GeneratedRegex(@"(?<pre>[A-Za-z]:[\\/]Users[\\/])(?!Public[\\/]|Default[\\/])[^\\/\s""'<>|:*?]+", RegexOptions.IgnoreCase)]
	private static partial Regex UserFolder();
}

/// <summary>Nixie 1.15 (report, R2): reads the newest lines of the logs and writes the anonymised file.</summary>
public static class ReportLog
{
	/// <summary>The most lines taken from Nixie's own log, and from playback's.</summary>
	public const int AppLines = 1500;

	public const int BackendLines = 400;

	/// <summary>A line longer than this is cut (one long line must not be the whole file).</summary>
	public const int LineChars = 600;

	/// <summary>Files kept in the reports folder; older ones are removed when a new one is saved.</summary>
	public const int FilesKept = 5;

	public const string FolderName = "Reports";

	/// <summary>The newest daily log of Nixie's (<c>log20261206.txt</c>, <c>log20261206_001.txt</c>); null when there is none.</summary>
	public static string? NewestAppLog(string logsFolder)
	{
		if (!Directory.Exists(logsFolder))
		{
			return null;
		}

		return new DirectoryInfo(logsFolder).EnumerateFiles("log*.txt").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
	}

	/// <summary>The last <paramref name="count"/> lines of a file that another process still writes (shared read); none when it can't be read.</summary>
	public static List<string> Tail(string? path, int count)
	{
		var lines = new Queue<string>();
		if (path is null || !File.Exists(path))
		{
			return [.. lines];
		}

		try
		{
			using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			using var reader = new StreamReader(stream);
			while (reader.ReadLine() is { } line)
			{
				lines.Enqueue(line);
				if (lines.Count > count)
				{
					lines.Dequeue();
				}
			}
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}

		return [.. lines];
	}

	/// <summary>The file's text: a header, then each log's recent lines, every line anonymised and cut to <see cref="LineChars"/>.</summary>
	public static string Compose(string version, DateTimeOffset when, IReadOnlyList<string> appLines, IReadOnlyList<string> backendLines, ReportLogScrub scrub)
	{
		var text = new StringBuilder();
		text.Append("Nixie ").Append(version).Append(" log for a problem report, saved ").AppendLine(when.ToString("yyyy-MM-dd h:mm tt zzz", System.Globalization.CultureInfo.InvariantCulture));
		text.AppendLine("Server addresses, server and user names, and tokens were removed on this PC before saving. Nothing was sent anywhere.");
		text.AppendLine("Read it before you share it.");
		Section(text, "Nixie's log (newest lines)", appLines, scrub);
		Section(text, "Playback's log (newest lines)", backendLines, scrub);
		return text.ToString();
	}

	private static void Section(StringBuilder text, string title, IReadOnlyList<string> lines, ReportLogScrub scrub)
	{
		text.AppendLine().Append("==== ").Append(title).Append(": ").Append(lines.Count).AppendLine(" lines ====");
		if (lines.Count == 0)
		{
			text.AppendLine("(no lines)");
			return;
		}

		foreach (var line in lines)
		{
			var clean = scrub.Scrub(line);
			text.AppendLine(clean.Length > LineChars ? clean[..LineChars] + " [cut]" : clean);
		}
	}

	/// <summary>
	/// Reads, anonymises and saves: <paramref name="reportsFolder"/>\nixie-log-for-report-&lt;time&gt;.txt. Returns the file's path. Only
	/// <see cref="FilesKept"/> of these files stay.
	/// </summary>
	public static string Save(string version, string logsFolder, string reportsFolder, ReportLogScrub scrub, DateTimeOffset when)
	{
		var text = Compose(version, when, Tail(NewestAppLog(logsFolder), AppLines), Tail(Path.Combine(logsFolder, "mpv-backend.log"), BackendLines), scrub);
		Directory.CreateDirectory(reportsFolder);
		var path = Path.Combine(reportsFolder, $"nixie-log-for-report-{when.ToLocalTime():yyyyMMdd-HHmmss}.txt");
		File.WriteAllText(path, text, new UTF8Encoding(false));
		foreach (var old in new DirectoryInfo(reportsFolder).EnumerateFiles("nixie-log-for-report-*.txt").Where(f => !string.Equals(f.FullName, path, StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => f.LastWriteTimeUtc).Skip(FilesKept - 1))
		{
			try
			{
				old.Delete();
			}
			catch (IOException)
			{
			}
		}

		return path;
	}
}
