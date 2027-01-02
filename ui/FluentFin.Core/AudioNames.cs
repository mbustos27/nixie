using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core;

/// <summary>What the commentary rule reads of one audio track. <see cref="Name"/> is the file's own, never a made-up display title.</summary>
public sealed record AudioFacts(string? Language, string? Name, int? Channels, bool Default)
{
	internal string Code { get; } = SubtitleStartRule.Code(Language);

	internal bool Description { get; } = AudioNames.SaysDescription(Name);

	internal bool Commentary { get; init; } = AudioNames.SaysCommentary(Name);

	/// <summary>Named commentary, and not believed.</summary>
	internal bool Doubted { get; init; }

	internal bool Extra => Commentary || Description;

	public static AudioFacts From(MediaStream stream)
	{
		ArgumentNullException.ThrowIfNull(stream);
		return new AudioFacts(stream.Language, stream.Title, stream.Channels, stream.IsDefault == true);
	}

	/// <summary>One of Silo's <c>audio_tracks</c>: the name in the file before Silo's own line for it.</summary>
	public static AudioFacts FromSilo(JsonElement track) => new(
		Text(track, "language"),
		Text(track, "embedded_title") ?? Text(track, "title"),
		track.TryGetProperty("channels", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n) ? n : null,
		track.TryGetProperty("default", out var d) && d.ValueKind == JsonValueKind.True);

	private static string? Text(JsonElement track, string name) =>
		track.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } text ? text : null;
}

/// <summary>
/// Nixie 1.25.3: which audio track is a commentary, and the one to start with when nobody picked (docs/BRIDGE.md §4). The same rule as the
/// backend's <c>audio_names.py</c> and Nixie for Android TV, with the same cases in each one's tests. A track named commentary is one, unless
/// it has surround sound and more channels than every other track of its language and no other of them is the default instead, or it alone is
/// the default and comes first beside tracks with no name and as many channels: some files have the names of their tracks swapped.
/// </summary>
public static partial class AudioNames
{
	private const int Stereo = 2;
	private const int ShortestName = 3;

	private static readonly Regex CommentaryWord = Word(
		"commentary", "audiokommentar", "kommentar", "commentaire", "commentaires", "comentario", "comentarios", "comentário", "comentários",
		"commento", "commenti", "commentaar", "komentarz", "komentář", "kommentár", "комментарий", "комментарии", "yorum");

	private static readonly Regex DescriptionWord = Word(
		"audio descriptions", "audio description", "descriptive audio", "descriptive", "described", "visually impaired", "audiodeskription",
		"sehbehindert", "hörfilmfassung", "hörfilm", "ad", "description audio", "audiodescripción", "audiodescrizione", "audiodescrição",
		"audiodescriptie", "syntolkning", "synstolkning", "synstolking", "kuvailutulkkaus", "audiodeskrypcja", "audiopopis", "тифлокомментарий",
		"sesli betimleme");

	private static readonly HashSet<string> Layouts = ["1.0", "2.0", "2.1", "4.0", "5.0", "5.1", "6.1", "7.1"];
	private static readonly HashSet<string> Units = ["ch", "channel", "channels", "kbps", "kbit", "kb", "khz", "hz", "bit"];
	private static readonly HashSet<string> Formats =
	[
		"stereo", "mono", "surround", "dolby", "digital", "plus", "atmos", "truehd", "ac3", "eac3", "dd", "ddp", "dts", "dtshd", "dtshdma",
		"dtsx", "hd", "ma", "hra", "aac", "heaac", "flac", "pcm", "lpcm", "opus", "vorbis", "mp3", "mp2",
	];

	internal static bool SaysCommentary(string? name) => name is not null && CommentaryWord.IsMatch(Fold(name));

	internal static bool SaysDescription(string? name) => name is not null && DescriptionWord.IsMatch(Fold(name));

	/// <summary>
	/// The place to start with when the server or a rule picked <paramref name="pick"/>: the normal audio of its language for a commentary or
	/// an audio description, else the first normal audio; <paramref name="pick"/> itself when the file has none.
	/// </summary>
	public static int Instead(int pick, IReadOnlyList<AudioFacts> audio)
	{
		ArgumentNullException.ThrowIfNull(audio);
		if (pick < 0 || pick >= audio.Count)
		{
			return pick;
		}

		var tracks = Read(audio);
		if (!tracks[pick].Extra)
		{
			return Normal(pick, tracks);
		}

		var code = tracks[pick].Code;
		var main = code.Length > 0 ? tracks.FindIndex(t => !t.Extra && t.Code == code) : -1;
		main = main >= 0 ? main : tracks.FindIndex(t => !t.Extra);
		return main >= 0 ? Normal(main, tracks) : pick;
	}

	/// <summary>The normal audio in a language; null when the file has none in it (a commentary alone is none).</summary>
	public static int? InLanguage(string language, IReadOnlyList<AudioFacts> audio)
	{
		ArgumentNullException.ThrowIfNull(audio);
		var code = SubtitleStartRule.Code(language);
		var tracks = Read(audio);
		var at = code.Length > 0 ? tracks.FindIndex(t => !t.Extra && t.Code == code) : -1;
		return at >= 0 ? Normal(at, tracks) : null;
	}

	/// <summary>The stream a file starts with when nobody picked: its default, else its first, a commentary never while there is a normal audio.</summary>
	public static MediaStream? Start(IReadOnlyList<MediaStream> audio, int? serversPick = null)
	{
		ArgumentNullException.ThrowIfNull(audio);
		if (audio.Count == 0)
		{
			return null;
		}

		var all = audio.ToList();
		var pick = serversPick is { } index ? all.FindIndex(x => x.Index == index) : -1;
		pick = pick >= 0 ? pick : Math.Max(0, all.FindIndex(x => x.IsDefault == true));
		return all[Instead(pick, [.. all.Select(AudioFacts.From)])];
	}

	private static List<AudioFacts> Read(IReadOnlyList<AudioFacts> audio) =>
		[.. audio.Select((t, at) => IsDoubted(at, audio) ? t with { Commentary = false, Doubted = true } : t)];

	// beside a doubted name, a nameless track of its language is likely the commentary: the doubted one plays
	private static int Normal(int pick, List<AudioFacts> tracks)
	{
		var picked = tracks[pick];
		if (picked.Extra || picked.Doubted)
		{
			return pick;
		}

		var main = tracks.FindIndex(t => t.Doubted && t.Code == picked.Code);
		main = main >= 0 ? main : tracks.FindIndex(t => t.Doubted && MayShare(t, picked));
		return main >= 0 && Nameless(picked, picked.Code.Length > 0 ? picked.Language : tracks[main].Language) ? main : pick;
	}

	private static bool IsDoubted(int at, IReadOnlyList<AudioFacts> audio)
	{
		var track = audio[at];
		if (!track.Commentary || track.Description)
		{
			return false;
		}

		var rivals = Enumerable.Range(0, audio.Count).Where(i => i != at && !audio[i].Description && MayShare(audio[i], track)).ToList();
		if (rivals.Count == 0)
		{
			return false;
		}

		List<AudioFacts> others = [.. rivals.Select(i => audio[i])];
		return Biggest(track, others) || (at < rivals[0] && OnlyNamed(track, others));
	}

	private static bool Biggest(AudioFacts track, List<AudioFacts> others) =>
		track.Channels is > Stereo and var channels && (track.Default || !others.Any(t => t.Default)) && others.All(t => t.Channels < channels);

	private static bool OnlyNamed(AudioFacts track, List<AudioFacts> others)
	{
		var main = others.Where(t => !t.Commentary).ToList();
		return track.Default && track.Channels is not null && main.Count > 0
			&& main.All(t => !t.Default && t.Channels == track.Channels && Nameless(t, t.Code.Length > 0 ? t.Language : track.Language));
	}

	// a track without a language may be in any
	private static bool MayShare(AudioFacts a, AudioFacts b) => a.Code.Length == 0 || b.Code.Length == 0 || a.Code == b.Code;

	// no name, or one that only repeats the language and the format ("English Stereo", "DTS 5.1 @ 768 kbps")
	private static bool Nameless(AudioFacts track, string? language)
	{
		if (string.IsNullOrWhiteSpace(track.Name))
		{
			return true;
		}

		var text = Fold(track.Name);
		string[] known = [.. new[] { TrackLabels.LanguageName(null, language), OwnName(language), language }.OfType<string>().Where(x => x.Trim().Length > 0)];
		if (known.Length > 0)
		{
			text = Word(known).Replace(text, " ");
		}

		var words = Breaks().Split(text).Select(w => Joins().Replace(w, "").Trim('.')).Where(w => w.Length > 0).ToList();
		var left = words.Where((w, i) => !SaysFormat(w, i + 1 < words.Count ? words[i + 1] : null)).ToList();
		return !left.Any(w => w.Any(char.IsDigit)) && left.Sum(w => w.Count(char.IsLetter)) < ShortestName;
	}

	// "stereo", "5.1", "ddp5.1", "6ch", and "768" before "kbps"; any other number is part of a name
	private static bool SaysFormat(string word, string? next)
	{
		if (Formats.Contains(word) || Units.Contains(word))
		{
			return true;
		}

		var unit = word.TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '.');
		if (unit.Length < word.Length)
		{
			return unit.Length > 0 ? Units.Contains(unit) : Layouts.Contains(word) || (next is not null && Units.Contains(next));
		}

		return Layouts.Any(x => word.EndsWith(x, StringComparison.Ordinal) && Formats.Contains(word[..^x.Length]));
	}

	private static string? OwnName(string? language)
	{
		var code = SubtitleStartRule.Code(language);
		try
		{
			return code.Length > 0 && CultureInfo.GetCultureInfo(code) is { NativeName: { Length: > 0 } name } && name != code ? name.Split('(')[0] : null;
		}
		catch (CultureNotFoundException)
		{
			return null;
		}
	}

	// case and accents don't count
	private static string Fold(string text) =>
		string.Concat(text.Normalize(NormalizationForm.FormKD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToLowerInvariant();

	// whole words, with any join between their parts ("audio-description")
	private static Regex Word(params string[] words) => new(
		@"(?<![^\W_])(?:" + string.Join('|', words.Select(w => string.Join(@"[\s\-_]*", Fold(w).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape)))) + @")(?![^\W_])",
		RegexOptions.CultureInvariant);

	[GeneratedRegex(@"[\s/|,@_()\[\]]+")]
	private static partial Regex Breaks();

	[GeneratedRegex("[-+:]")]
	private static partial Regex Joins();
}
