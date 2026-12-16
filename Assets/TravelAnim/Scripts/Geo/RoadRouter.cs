using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace TravelAnim
{
	/// <summary>
	/// Fetches road / cycling / walking routes from an OSRM compatible server.
	/// Results are stored in the leg (and therefore in the project file), so rendering never depends on the network.
	/// </summary>
	public static class RoadRouter
	{
		// Public demo servers (fair use only). Can be replaced by your own OSRM instance.
		public static string CarEndpoint = "https://router.project-osrm.org/route/v1/driving";
		public static string BikeEndpoint = "https://routing.openstreetmap.de/routed-bike/route/v1/driving";
		public static string FootEndpoint = "https://routing.openstreetmap.de/routed-foot/route/v1/driving";

		public static string EndpointFor(string profile)
		{
			switch (profile)
			{
				case "bike": return BikeEndpoint;
				case "foot": return FootEndpoint;
				default: return CarEndpoint;
			}
		}

		public static IEnumerator FetchRoute(GeoPoint from, GeoPoint to, string profile, System.Action<List<GeoPoint>, string> onDone)
		{
			var ci = System.Globalization.CultureInfo.InvariantCulture;
			string url = string.Format(ci, "{0}/{1:0.######},{2:0.######};{3:0.######},{4:0.######}?overview=full&geometries=geojson",
				EndpointFor(profile), from.lon, from.lat, to.lon, to.lat);
			using (var req = UnityWebRequest.Get(url))
			{
				req.timeout = 30;
				yield return req.SendWebRequest();
				if (req.result != UnityWebRequest.Result.Success)
				{
					onDone?.Invoke(null, $"Routing request failed: {req.error}");
					yield break;
				}
				List<GeoPoint> result = null;
				string error = null;
				try
				{
					result = ParseOsrm(req.downloadHandler.text, out error);
				}
				catch (System.Exception e)
				{
					error = "Could not parse routing response: " + e.Message;
				}
				onDone?.Invoke(result, error);
			}
		}

		public static List<GeoPoint> ParseOsrm(string json, out string error)
		{
			error = null;
			var root = JObject.Parse(json);
			string code = (string)root["code"];
			if (code != "Ok")
			{
				error = "Routing failed: " + (code ?? "unknown") + " " + (string)root["message"];
				return null;
			}
			var coords = root["routes"]?[0]?["geometry"]?["coordinates"] as JArray;
			if (coords == null || coords.Count < 2)
			{
				error = "Routing response contained no geometry";
				return null;
			}
			var dirs = new List<Vector3>(coords.Count);
			foreach (var c in coords)
			{
				dirs.Add(GeoUtil.ToDirection((double)c[1], (double)c[0]));
			}
			// Simplify to roughly 150 m tolerance to keep project files small
			dirs = GeoUtil.Simplify(dirs, 0.0015f);
			var result = new List<GeoPoint>(dirs.Count);
			foreach (var d in dirs)
			{
				var g = GeoUtil.ToGeo(d);
				result.Add(new GeoPoint(System.Math.Round(g.lat, 5), System.Math.Round(g.lon, 5)));
			}
			return result;
		}
	}
}
