using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace TravelAnim
{
	/// <summary>Reads a track (list of lat/lon points) from GPX, KML, GeoJSON or simple CSV text.</summary>
	public static class TrackImporter
	{
		static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

		public static List<GeoPoint> Parse(string text, out string format)
		{
			text = text.Trim();
			if (text.StartsWith("{") || text.StartsWith("["))
			{
				format = "GeoJSON";
				return ParseGeoJson(text);
			}
			if (text.Contains("<gpx") || text.Contains("<trkpt") || text.Contains("<rtept"))
			{
				format = "GPX";
				return ParseGpx(text);
			}
			if (text.Contains("<kml") || text.Contains("<coordinates"))
			{
				format = "KML";
				return ParseKml(text);
			}
			format = "CSV";
			return ParseCsv(text);
		}

		public static List<GeoPoint> ParseGpx(string text)
		{
			var result = new List<GeoPoint>();
			// Prefer track points, then route points, then waypoints
			foreach (string tag in new[] { "trkpt", "rtept", "wpt" })
			{
				var regex = new Regex("<" + tag + "\\b([^>]*)>", RegexOptions.IgnoreCase);
				foreach (Match m in regex.Matches(text))
				{
					string attrs = m.Groups[1].Value;
					var lat = Regex.Match(attrs, "lat\\s*=\\s*[\"']([-+0-9.eE]+)[\"']");
					var lon = Regex.Match(attrs, "lon\\s*=\\s*[\"']([-+0-9.eE]+)[\"']");
					if (lat.Success && lon.Success)
					{
						result.Add(new GeoPoint(double.Parse(lat.Groups[1].Value, Ci), double.Parse(lon.Groups[1].Value, Ci)));
					}
				}
				if (result.Count >= 2) break;
				result.Clear();
			}
			return result;
		}

		public static List<GeoPoint> ParseKml(string text)
		{
			var result = new List<GeoPoint>();
			foreach (Match m in Regex.Matches(text, "<coordinates>(.*?)</coordinates>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
			{
				foreach (string tuple in Regex.Split(m.Groups[1].Value.Trim(), "\\s+"))
				{
					var parts = tuple.Split(',');
					if (parts.Length >= 2 && double.TryParse(parts[0], NumberStyles.Float, Ci, out double lon) && double.TryParse(parts[1], NumberStyles.Float, Ci, out double lat))
					{
						result.Add(new GeoPoint(lat, lon));
					}
				}
			}
			return result;
		}

		public static List<GeoPoint> ParseGeoJson(string text)
		{
			var result = new List<GeoPoint>();
			var token = JToken.Parse(text);
			Collect(token, result);
			return result;
		}

		static void Collect(JToken token, List<GeoPoint> result)
		{
			if (token is JObject obj)
			{
				string type = (string)obj["type"];
				if (type == "FeatureCollection")
				{
					foreach (var f in obj["features"] ?? new JArray()) Collect(f, result);
				}
				else if (type == "Feature")
				{
					Collect(obj["geometry"], result);
				}
				else if (type == "GeometryCollection")
				{
					foreach (var g in obj["geometries"] ?? new JArray()) Collect(g, result);
				}
				else if (type == "LineString" || type == "MultiPoint")
				{
					AddCoords(obj["coordinates"] as JArray, result);
				}
				else if (type == "MultiLineString" || type == "Polygon")
				{
					foreach (var line in obj["coordinates"] ?? new JArray()) AddCoords(line as JArray, result);
				}
			}
			else if (token is JArray arr)
			{
				// Plain array of [lon, lat] pairs
				AddCoords(arr, result);
			}
		}

		static void AddCoords(JArray coords, List<GeoPoint> result)
		{
			if (coords == null) return;
			foreach (var c in coords)
			{
				if (c is JArray pair && pair.Count >= 2 && pair[0].Type != JTokenType.Array)
				{
					result.Add(new GeoPoint((double)pair[1], (double)pair[0]));
				}
			}
		}

		/// <summary>One "lat,lon" (or "lat;lon" / "lat lon") pair per line. Header lines are ignored.</summary>
		public static List<GeoPoint> ParseCsv(string text)
		{
			var result = new List<GeoPoint>();
			foreach (string raw in text.Split('\n'))
			{
				var parts = Regex.Split(raw.Trim(), "[,;\\t ]+");
				if (parts.Length >= 2 && double.TryParse(parts[0], NumberStyles.Float, Ci, out double lat) && double.TryParse(parts[1], NumberStyles.Float, Ci, out double lon))
				{
					if (System.Math.Abs(lat) <= 90 && System.Math.Abs(lon) <= 180)
					{
						result.Add(new GeoPoint(lat, lon));
					}
				}
			}
			return result;
		}
	}
}
