using System.Collections.Concurrent;

namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.16 (optimization, stage 0): one shared copy of every short string, string list and person that many index
/// entries hold alike ("Drama", "United States", "PG-13", a director's name, ["Drama", "Thriller"]). Before it every
/// <see cref="IndexEntry"/> kept its own copy: at 25,000 titles the index cost about +245 MB in memory for a 21 MB file.
/// The pool is bounded (<see cref="MaxEntries"/>) and keeps only short values, so a library of unique names cannot grow
/// it without limit; past the bound a value is returned as it came, never refused. Lists are treated as read-only.
/// </summary>
internal static class IndexPool
{
	internal const int MaxEntries = 400_000;
	private const int MaxLength = 80;

	private static readonly ConcurrentDictionary<string, string> Strings = new(StringComparer.Ordinal);
	private static readonly ConcurrentDictionary<string, string[]> Lists = new(StringComparer.Ordinal);
	private static readonly ConcurrentDictionary<(string Name, string Kind), IndexPerson> People = new();

	/// <summary>How many values the pool holds (tests).</summary>
	internal static int Count => Strings.Count + Lists.Count + People.Count;

	/// <summary>Empties the pool (tests): what is already shared stays as it is, new values are pooled again.</summary>
	internal static void Clear()
	{
		Strings.Clear();
		Lists.Clear();
		People.Clear();
	}

	public static string? Of(string? value)
	{
		if (value is null || value.Length == 0 || value.Length > MaxLength)
		{
			return value;
		}

		if (Strings.TryGetValue(value, out var shared))
		{
			return shared;
		}

		return Strings.Count < MaxEntries ? Strings.GetOrAdd(value, value) : value;
	}

	public static string[] Of(string[]? values)
	{
		if (values is null || values.Length == 0)
		{
			return [];
		}

		var parts = new string[values.Length];
		for (var i = 0; i < values.Length; i++)
		{
			if (values[i] is null)
			{
				return values; // a damaged list stays as it was (the builders' guard sees it as before)
			}

			parts[i] = Of(values[i])!;
		}

		if (parts.Length > 12)
		{
			return parts; // a long list is rarely shared
		}

		var key = string.Join('\u0001', parts);
		if (Lists.TryGetValue(key, out var shared))
		{
			return shared;
		}

		return Lists.Count < MaxEntries ? Lists.GetOrAdd(key, parts) : parts;
	}

	public static IndexPerson[] Of(IndexPerson[]? values)
	{
		if (values is null || values.Length == 0)
		{
			return [];
		}

		var result = new IndexPerson[values.Length];
		for (var i = 0; i < values.Length; i++)
		{
			result[i] = Of(values[i]);
		}

		return result;
	}

	private static IndexPerson Of(IndexPerson person)
	{
		if (person is null || person.Id is not null)
		{
			return person!; // an id makes it this person's alone (older saved indexes)
		}

		var key = (person.Name, person.Kind);
		if (People.TryGetValue(key, out var shared))
		{
			return shared;
		}

		if (People.Count >= MaxEntries)
		{
			return person;
		}

		var pooled = new IndexPerson(Of(person.Name) ?? "", null, Of(person.Kind) ?? "");
		return People.GetOrAdd((pooled.Name, pooled.Kind), pooled);
	}
}
