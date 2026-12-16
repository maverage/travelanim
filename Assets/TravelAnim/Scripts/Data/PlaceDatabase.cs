using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace TravelAnim
{
	public class CountryInfo
	{
		public string iso2;
		public string iso3;
		public string name;
		public string continent;
		public string capital;
	}

	/// <summary>A search result that can be turned into a route stop.</summary>
	public class PlaceResult
	{
		public PlaceKind kind;
		public string name;
		/// <summary>Secondary text shown in search results (region, airport city, ...).</summary>
		public string detail;
		public string countryCode;
		public string countryName;
		public double lat;
		public double lon;
		public string code;
		public long population;
		public float score;

		public string DisplayLine
		{
			get
			{
				string prefix = kind == PlaceKind.Airport ? $"[{code}] " : kind == PlaceKind.Landmark ? "[Sight] " : kind == PlaceKind.Coordinate ? "[GPS] " : "";
				string region = string.IsNullOrEmpty(detail) ? "" : detail + ", ";
				return $"{prefix}{name}  -  {region}{countryName}";
			}
		}

		public RouteStop ToStop()
		{
			string label = name;
			// For airports use the city name as label (as travel videos usually do)
			if (kind == PlaceKind.Airport && !string.IsNullOrEmpty(detail)) label = detail;
			return new RouteStop
			{
				name = label,
				country = countryName ?? "",
				countryCode = countryCode ?? "",
				lat = lat,
				lon = lon,
				kind = kind,
				code = code ?? "",
			};
		}
	}

	/// <summary>
	/// Offline place database: ~170k cities (GeoNames), ~5k airports (OurAirports), countries and curated landmarks.
	/// Data is read from StreamingAssets/TravelAnim/Data. Loading is thread safe (no Unity API calls).
	/// </summary>
	public class PlaceDatabase
	{
		static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

		public readonly Dictionary<string, CountryInfo> countries = new Dictionary<string, CountryInfo>();

		// Cities (struct of arrays, sorted by population)
		string[] cityName, cityNorm, cityCountry, cityAdmin;
		float[] cityLat, cityLon;
		int[] cityPop;

		// Airports
		string[] apIata, apIcao, apName, apNorm, apCity, apCityNorm, apCountry;
		float[] apLat, apLon;
		char[] apSize;

		// Landmarks
		string[] lmName, lmNorm, lmCountry, lmKind;
		float[] lmLat, lmLon;

		public int CityCount => cityName?.Length ?? 0;
		public int AirportCount => apIata?.Length ?? 0;
		public int LandmarkCount => lmName?.Length ?? 0;

		public static string DefaultFolder => System.IO.Path.Combine(Application.streamingAssetsPath, "TravelAnim", "Data");

		/// <summary>Loads all data files from a folder. Missing files are skipped.</summary>
		public static PlaceDatabase Load(string folder)
		{
			var db = new PlaceDatabase();
			db.LoadCountries(System.IO.Path.Combine(folder, "countries.tsv"));
			db.LoadCities(System.IO.Path.Combine(folder, "cities.tsv"));
			db.LoadAirports(System.IO.Path.Combine(folder, "airports.tsv"));
			db.LoadLandmarks(System.IO.Path.Combine(folder, "landmarks.tsv"));
			return db;
		}

		static IEnumerable<string[]> ReadTsv(string path)
		{
			if (!File.Exists(path)) yield break;
			foreach (string line in File.ReadLines(path, Encoding.UTF8))
			{
				if (line.Length == 0 || line[0] == '#') continue;
				yield return line.Split('\t');
			}
		}

		static float F(string s) => float.Parse(s, Ci);

		void LoadCountries(string path)
		{
			foreach (var p in ReadTsv(path))
			{
				if (p.Length < 3) continue;
				var c = new CountryInfo { iso2 = p[0], iso3 = p[1], name = p[2], continent = p.Length > 3 ? p[3] : "", capital = p.Length > 4 ? p[4] : "" };
				countries[c.iso2.ToUpperInvariant()] = c;
			}
		}

		void LoadCities(string path)
		{
			var name = new List<string>(); var cc = new List<string>(); var adm = new List<string>();
			var lat = new List<float>(); var lon = new List<float>(); var pop = new List<int>();
			foreach (var p in ReadTsv(path))
			{
				if (p.Length < 6) continue;
				name.Add(p[0]); cc.Add(p[1]); adm.Add(p[2]); lat.Add(F(p[3])); lon.Add(F(p[4]));
				pop.Add(int.TryParse(p[5], NumberStyles.Integer, Ci, out int v) ? v : 0);
			}
			cityName = name.ToArray(); cityCountry = cc.ToArray(); cityAdmin = adm.ToArray();
			cityLat = lat.ToArray(); cityLon = lon.ToArray(); cityPop = pop.ToArray();
			cityNorm = new string[cityName.Length];
			for (int i = 0; i < cityName.Length; i++) cityNorm[i] = Normalize(cityName[i]);
			// Region codes are only meaningful for display in a few countries; make them readable where possible
		}

		void LoadAirports(string path)
		{
			var iata = new List<string>(); var icao = new List<string>(); var name = new List<string>(); var city = new List<string>();
			var cc = new List<string>(); var lat = new List<float>(); var lon = new List<float>(); var size = new List<char>();
			foreach (var p in ReadTsv(path))
			{
				if (p.Length < 8) continue;
				iata.Add(p[0]); icao.Add(p[1]); name.Add(p[2]); city.Add(p[3]); cc.Add(p[4]);
				lat.Add(F(p[5])); lon.Add(F(p[6])); size.Add(p[7].Length > 0 ? p[7][0] : 'S');
			}
			apIata = iata.ToArray(); apIcao = icao.ToArray(); apName = name.ToArray(); apCity = city.ToArray(); apCountry = cc.ToArray();
			apLat = lat.ToArray(); apLon = lon.ToArray(); apSize = size.ToArray();
			apNorm = new string[apName.Length];
			apCityNorm = new string[apName.Length];
			for (int i = 0; i < apName.Length; i++)
			{
				apNorm[i] = Normalize(apName[i]);
				apCityNorm[i] = Normalize(apCity[i]);
			}
		}

		void LoadLandmarks(string path)
		{
			var name = new List<string>(); var cc = new List<string>(); var lat = new List<float>(); var lon = new List<float>(); var kind = new List<string>();
			foreach (var p in ReadTsv(path))
			{
				if (p.Length < 4) continue;
				name.Add(p[0]); cc.Add(p[1]); lat.Add(F(p[2])); lon.Add(F(p[3])); kind.Add(p.Length > 4 ? p[4] : "");
			}
			lmName = name.ToArray(); lmCountry = cc.ToArray(); lmLat = lat.ToArray(); lmLon = lon.ToArray(); lmKind = kind.ToArray();
			lmNorm = new string[lmName.Length];
			for (int i = 0; i < lmName.Length; i++) lmNorm[i] = Normalize(lmName[i]);
		}

		/// <summary>Lower case, without diacritics, for accent insensitive matching ("Zurich" finds "Zürich").</summary>
		public static string Normalize(string s)
		{
			if (string.IsNullOrEmpty(s)) return "";
			string d = s.Normalize(NormalizationForm.FormD);
			var sb = new StringBuilder(d.Length);
			foreach (char c in d)
			{
				var cat = CharUnicodeInfo.GetUnicodeCategory(c);
				if (cat == UnicodeCategory.NonSpacingMark) continue;
				switch (c)
				{
					case 'ß': sb.Append("ss"); break;
					case 'ø': case 'Ø': sb.Append('o'); break;
					case 'æ': case 'Æ': sb.Append("ae"); break;
					case 'œ': case 'Œ': sb.Append("oe"); break;
					case 'ł': case 'Ł': sb.Append('l'); break;
					case 'đ': case 'Đ': sb.Append('d'); break;
					case 'ı': sb.Append('i'); break;
					case '’': case '`': sb.Append('\''); break;
					default: sb.Append(char.ToLowerInvariant(c)); break;
				}
			}
			return sb.ToString();
		}

		public string CountryName(string iso2)
		{
			if (string.IsNullOrEmpty(iso2)) return "";
			if (countries.TryGetValue(iso2.ToUpperInvariant(), out var c)) return c.name;
			switch (iso2.ToUpperInvariant())
			{
				case "GB-ENG": return "England";
				case "GB-SCT": return "Scotland";
				case "GB-WLS": return "Wales";
				case "GB-NIR": return "Northern Ireland";
			}
			return iso2;
		}

		/// <summary>Finds a country code from a (partial) country name or code.</summary>
		public string FindCountryCode(string text)
		{
			if (string.IsNullOrWhiteSpace(text)) return null;
			string t = text.Trim();
			if (t.Length == 2 && countries.ContainsKey(t.ToUpperInvariant())) return t.ToUpperInvariant();
			string n = Normalize(t);
			foreach (var c in countries.Values)
			{
				if (Normalize(c.name) == n || (c.iso3 ?? "").ToLowerInvariant() == n) return c.iso2;
			}
			foreach (var c in countries.Values)
			{
				if (n.Length >= 3 && Normalize(c.name).StartsWith(n)) return c.iso2;
			}
			return null;
		}

		static readonly Regex CoordinateRegex = new Regex(@"^\s*([-+]?\d+(?:\.\d+)?)\s*°?\s*([NSns])?\s*[,; ]\s*([-+]?\d+(?:\.\d+)?)\s*°?\s*([EWew])?\s*$");

		static float MatchScore(string norm, string q)
		{
			if (norm.Length == 0) return 0;
			if (norm == q) return 3;
			if (norm.StartsWith(q, System.StringComparison.Ordinal)) return 2;
			if (q.Length >= 2)
			{
				int idx = norm.IndexOf(q, System.StringComparison.Ordinal);
				if (idx > 0)
				{
					char before = norm[idx - 1];
					if (before == ' ' || before == '-' || before == '(' || before == '\'') return 1.4f;
					if (q.Length >= 4) return 0.6f;
				}
			}
			return 0;
		}

		/// <summary>
		/// Searches cities, airports (IATA/ICAO code, name or city) and landmarks.
		/// "Paris, US" or "Paris, United States" restricts the country. "48.85, 2.35" returns a coordinate.
		/// </summary>
		public List<PlaceResult> Search(string query, int maxResults = 30, bool includeCities = true, bool includeAirports = true, bool includeLandmarks = true)
		{
			var results = new List<PlaceResult>();
			if (string.IsNullOrWhiteSpace(query)) return results;
			query = query.Trim();

			var cm = CoordinateRegex.Match(query);
			if (cm.Success)
			{
				double lat = double.Parse(cm.Groups[1].Value, Ci);
				double lon = double.Parse(cm.Groups[3].Value, Ci);
				if (cm.Groups[2].Success && char.ToUpperInvariant(cm.Groups[2].Value[0]) == 'S') lat = -System.Math.Abs(lat);
				if (cm.Groups[4].Success && char.ToUpperInvariant(cm.Groups[4].Value[0]) == 'W') lon = -System.Math.Abs(lon);
				if (System.Math.Abs(lat) <= 90 && System.Math.Abs(lon) <= 180)
				{
					var nearest = NearestCity(lat, lon, 50);
					results.Add(new PlaceResult
					{
						kind = PlaceKind.Coordinate,
						name = nearest != null ? nearest.name : GeoUtil.FormatCoordinate(lat, lon),
						detail = GeoUtil.FormatCoordinate(lat, lon),
						countryCode = nearest?.countryCode ?? "",
						countryName = nearest?.countryName ?? "",
						lat = lat,
						lon = lon,
						score = 10000
					});
					return results;
				}
			}

			string countryFilter = null;
			int comma = query.LastIndexOf(',');
			if (comma > 0)
			{
				countryFilter = FindCountryCode(query.Substring(comma + 1));
				if (countryFilter != null) query = query.Substring(0, comma);
			}
			string q = Normalize(query.Trim());
			if (q.Length == 0) return results;
			string qUpper = query.Trim().ToUpperInvariant();

			if (includeAirports && apIata != null)
			{
				for (int i = 0; i < apIata.Length; i++)
				{
					if (countryFilter != null && apCountry[i] != countryFilter) continue;
					float sizeBonus = apSize[i] == 'L' ? 1f : apSize[i] == 'M' ? 0.6f : 0.3f;
					float s = 0;
					if (qUpper.Length == 3 && apIata[i] == qUpper) s = 5000;
					else if (qUpper.Length == 4 && apIcao[i] == qUpper) s = 4900;
					else
					{
						float m = Mathf.Max(MatchScore(apCityNorm[i], q) * 0.9f, MatchScore(apNorm[i], q));
						if (m > 0) s = 600 * m + 200 * sizeBonus;
					}
					if (s > 0)
					{
						results.Add(new PlaceResult
						{
							kind = PlaceKind.Airport,
							name = apName[i],
							detail = apCity[i],
							code = apIata[i],
							countryCode = apCountry[i],
							countryName = CountryName(apCountry[i]),
							lat = apLat[i],
							lon = apLon[i],
							score = s
						});
					}
				}
			}

			if (includeLandmarks && lmName != null)
			{
				for (int i = 0; i < lmName.Length; i++)
				{
					if (countryFilter != null && lmCountry[i] != countryFilter) continue;
					float m = MatchScore(lmNorm[i], q);
					if (m > 0)
					{
						results.Add(new PlaceResult
						{
							kind = PlaceKind.Landmark,
							name = lmName[i],
							detail = lmKind[i],
							countryCode = lmCountry[i],
							countryName = CountryName(lmCountry[i]),
							lat = lmLat[i],
							lon = lmLon[i],
							score = 900 * m + 350
						});
					}
				}
			}

			if (includeCities && cityName != null)
			{
				for (int i = 0; i < cityName.Length; i++)
				{
					if (countryFilter != null && cityCountry[i] != countryFilter) continue;
					float m = MatchScore(cityNorm[i], q);
					if (m <= 0) continue;
					float popScore = Mathf.Log10(cityPop[i] + 10) * 140; // 1k -> 420, 10M -> 980
					bool isCapital = countries.TryGetValue(cityCountry[i], out var ci) && ci.capital == cityName[i];
					results.Add(new PlaceResult
					{
						kind = PlaceKind.City,
						name = cityName[i],
						detail = DisplayAdmin(cityCountry[i], cityAdmin[i]),
						countryCode = cityCountry[i],
						countryName = CountryName(cityCountry[i]),
						lat = cityLat[i],
						lon = cityLon[i],
						population = cityPop[i],
						score = 700 * m + popScore + (isCapital ? 150 : 0)
					});
				}
			}

			results.Sort((a, b) => b.score.CompareTo(a.score));
			if (results.Count > maxResults) results.RemoveRange(maxResults, results.Count - maxResults);
			return results;
		}

		static string DisplayAdmin(string cc, string admin)
		{
			// GeoNames admin1 codes are numeric for most countries; only show readable names (e.g. US states)
			if (string.IsNullOrEmpty(admin)) return "";
			foreach (char c in admin)
			{
				if (char.IsDigit(c)) return "";
			}
			return admin.Length > 2 || cc == "US" ? admin : "";
		}

		/// <summary>Nearest city within maxKm (linear scan, fine for occasional use).</summary>
		public PlaceResult NearestCity(double lat, double lon, double maxKm)
		{
			if (cityName == null) return null;
			Vector3 p = GeoUtil.ToDirection(lat, lon);
			float best = (float)(maxKm / GeoUtil.EarthRadiusKm);
			int bestIndex = -1;
			float cosMax = Mathf.Cos(best);
			for (int i = 0; i < cityName.Length; i++)
			{
				// Quick reject by latitude
				if (Mathf.Abs(cityLat[i] - (float)lat) * Mathf.Deg2Rad > best) continue;
				Vector3 c = GeoUtil.ToDirection(cityLat[i], cityLon[i]);
				float dot = Vector3.Dot(p, c);
				if (dot < cosMax) continue;
				float a = GeoUtil.Angle(p, c);
				// Prefer bigger cities when they are similarly close
				float weighted = a * (1.0f - Mathf.Clamp01(Mathf.Log10(cityPop[i] + 10) / 20f));
				if (weighted < best)
				{
					best = weighted;
					bestIndex = i;
				}
			}
			if (bestIndex < 0) return null;
			return new PlaceResult
			{
				kind = PlaceKind.City,
				name = cityName[bestIndex],
				countryCode = cityCountry[bestIndex],
				countryName = CountryName(cityCountry[bestIndex]),
				lat = cityLat[bestIndex],
				lon = cityLon[bestIndex],
				population = cityPop[bestIndex]
			};
		}

		/// <summary>Best match for a name (used by the command line and sample loading).</summary>
		public PlaceResult FindBest(string query)
		{
			var r = Search(query, 1);
			return r.Count > 0 ? r[0] : null;
		}
	}
}
