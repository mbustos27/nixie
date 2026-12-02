using System.Globalization;

namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.10 (silo, B1): a country as the categories' rules name it. A Jellyfin server's TMDb plugin keeps a title's production countries
/// by TMDb's English names ("United Kingdom", "South Korea"), which the rules use (Data\micro-genres.json); Silo's Jellyfin layer sends
/// ISO 3166-1 codes ("GB", "KR"), so no country rule matched there. A two-letter code is read as TMDb's name for it; any other value is
/// kept as it is.
/// </summary>
public static class CountryNames
{
	// TMDb's names where they differ from the plain English one, and the countries whose films the catalogue names
	private static readonly Dictionary<string, string> s_tmdb = new(StringComparer.OrdinalIgnoreCase)
	{
		["US"] = "United States of America",
		["GB"] = "United Kingdom",
		["UK"] = "United Kingdom",
		["KR"] = "South Korea",
		["KP"] = "North Korea",
		["HK"] = "Hong Kong",
		["MO"] = "Macao",
		["TW"] = "Taiwan",
		["CN"] = "China",
		["JP"] = "Japan",
		["FR"] = "France",
		["DE"] = "Germany",
		["IT"] = "Italy",
		["ES"] = "Spain",
		["SE"] = "Sweden",
		["NO"] = "Norway",
		["DK"] = "Denmark",
		["FI"] = "Finland",
		["IS"] = "Iceland",
		["IE"] = "Ireland",
		["NL"] = "Netherlands",
		["BE"] = "Belgium",
		["CH"] = "Switzerland",
		["AT"] = "Austria",
		["PL"] = "Poland",
		["CZ"] = "Czech Republic",
		["SK"] = "Slovakia",
		["HU"] = "Hungary",
		["RO"] = "Romania",
		["BG"] = "Bulgaria",
		["GR"] = "Greece",
		["PT"] = "Portugal",
		["RU"] = "Russia",
		["UA"] = "Ukraine",
		["TR"] = "Turkey",
		["IL"] = "Israel",
		["IR"] = "Iran",
		["IN"] = "India",
		["PK"] = "Pakistan",
		["TH"] = "Thailand",
		["VN"] = "Vietnam",
		["PH"] = "Philippines",
		["ID"] = "Indonesia",
		["MY"] = "Malaysia",
		["SG"] = "Singapore",
		["AU"] = "Australia",
		["NZ"] = "New Zealand",
		["CA"] = "Canada",
		["MX"] = "Mexico",
		["BR"] = "Brazil",
		["AR"] = "Argentina",
		["CL"] = "Chile",
		["CO"] = "Colombia",
		["PE"] = "Peru",
		["ZA"] = "South Africa",
		["NG"] = "Nigeria",
		["EG"] = "Egypt",
		["MA"] = "Morocco",
		["SU"] = "Soviet Union",
		["XC"] = "Czechoslovakia",
		["XG"] = "East Germany",
		["YU"] = "Yugoslavia",
		["LU"] = "Luxembourg",
		["EE"] = "Estonia",
		["LV"] = "Latvia",
		["LT"] = "Lithuania",
		["RS"] = "Serbia",
		["HR"] = "Croatia",
		["SI"] = "Slovenia",
		["BA"] = "Bosnia and Herzegovina",
		["AE"] = "United Arab Emirates",
		["SA"] = "Saudi Arabia",
		["LB"] = "Lebanon",
		["JO"] = "Jordan",
	};

	// the review's nit: each other code's name (or the code itself, when .NET knows no such region) worked out once
	private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> s_region = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>The rules' name of a country: TMDb's for a two-letter code, else the value as it is (trimmed).</summary>
	public static string Name(string value)
	{
		var v = value.Trim();
		if (v.Length != 2 || !char.IsAsciiLetter(v[0]) || !char.IsAsciiLetter(v[1]))
		{
			return v;
		}

		if (s_tmdb.TryGetValue(v, out var name))
		{
			return name;
		}

		return s_region.GetOrAdd(v, static code =>
		{
			try
			{
				return new RegionInfo(code.ToUpperInvariant()).EnglishName;
			}
			catch (ArgumentException)
			{
				return code; // not a region .NET knows: as it came (and not asked again)
			}
		});
	}

	/// <summary>Each value named (<see cref="Name"/>), each once; the same array when none is a code.</summary>
	public static string[] Named(string[] values)
	{
		if (!Array.Exists(values, x => x.Trim().Length == 2))
		{
			return values;
		}

		return [.. values.Select(Name).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
	}
}
