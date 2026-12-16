using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using UnityEngine;

namespace TravelAnim
{
	[System.Serializable]
	public class GeoPoint
	{
		public double lat;
		public double lon;

		public GeoPoint() { }
		public GeoPoint(double lat, double lon)
		{
			this.lat = lat;
			this.lon = lon;
		}
	}

	/// <summary>A place the journey visits.</summary>
	[System.Serializable]
	public class RouteStop
	{
		public string name = "";
		public string country = "";
		/// <summary>ISO 3166-1 alpha-2 code (used for the flag), e.g. "US". Sub-national flags such as "GB-SCT" are supported.</summary>
		public string countryCode = "";
		public double lat;
		public double lon;
		[JsonConverter(typeof(StringEnumConverter))]
		public PlaceKind kind = PlaceKind.City;
		/// <summary>Airport IATA code or other short code (informational).</summary>
		public string code = "";

		public bool showLabel = true;
		public bool fireworks;
		/// <summary>Optional label text overrides (empty = use name / country).</summary>
		public string labelTitle = "";
		public string labelSubtitle = "";
		/// <summary>Seconds spent at this stop (negative = use the project default).</summary>
		public float stayDuration = -1;

		public RouteStop Clone() => (RouteStop)MemberwiseClone();
	}

	/// <summary>The journey between two consecutive stops.</summary>
	[System.Serializable]
	public class RouteLeg
	{
		[JsonConverter(typeof(StringEnumConverter))]
		public TransportMode mode = TransportMode.Plane;
		/// <summary>Vehicle id from vehicles.json (empty = default vehicle for the mode).</summary>
		public string vehicleId = "";
		/// <summary>Optional label shown instead of the vehicle name, e.g. "VIP Sleeper Bus".</summary>
		public string caption = "";
		/// <summary>Optional flight or train number shown after the vehicle, e.g. "EK50" or "HĐ3".</summary>
		public string flightNumber = "";
		[JsonConverter(typeof(StringEnumConverter))]
		public PathSource pathSource = PathSource.Auto;
		/// <summary>Travel duration in seconds (0 = automatic, based on distance).</summary>
		public float duration = 0;
		/// <summary>Multiplier for the height of flight arcs.</summary>
		public float arcHeight = 1;
		/// <summary>Optional line colour override (hex, e.g. "#FFAA00"; empty = project colour).</summary>
		public string lineColor = "";
		/// <summary>Cached or custom path geometry (lat/lon in degrees), e.g. fetched road route or imported GPX track.</summary>
		public List<GeoPoint> path = new List<GeoPoint>();
		/// <summary>Which source produced the cached path ("osrm-car", "gpx", ...). Informational.</summary>
		public string pathInfo = "";

		public RouteLeg Clone()
		{
			var c = (RouteLeg)MemberwiseClone();
			c.path = new List<GeoPoint>(path);
			return c;
		}
	}

	[System.Serializable]
	public class StyleSettings
	{
		[JsonConverter(typeof(StringEnumConverter))]
		public CameraMode cameraMode = CameraMode.Cinematic;

		[Header("Route line")]
		public string lineColor = "#D7262B";
		/// <summary>Line width in pixels at 1080p (scales with output resolution).</summary>
		public float lineWidth = 5f;
		public string outlineColor = "#FFFFFF";
		public float outlineWidth = 1.5f;
		public float outlineOpacity = 0.55f;
		/// <summary>Draw ship and walking legs with dashes.</summary>
		public bool dashedSeaAndWalk = true;
		/// <summary>Show the not-yet-travelled part of the route as a faint line.</summary>
		public bool showUpcomingRoute = false;
		public float upcomingRouteOpacity = 0.3f;

		[Header("Labels")]
		public bool showLabels = true;
		public bool showCountry = true;
		public bool showFlags = true;
		public bool uppercaseLabels = true;
		public float labelScale = 1f;
		/// <summary>Keep labels of already visited stops on screen (smaller).</summary>
		public bool keepVisitedLabels = false;
		public bool showStopMarkers = true;
		public bool darkLabels = false;

		[Header("Vehicle")]
		public float vehicleScale = 1f;

		[Header("Timing (seconds)")]
		public float introDuration = 3f;
		public float stayDuration = 1.6f;
		public float outroDuration = 4f;
		/// <summary>Global speed factor for automatic leg durations (2 = twice as fast).</summary>
		public float speed = 1f;

		[Header("Camera")]
		/// <summary>Cinematic camera tilt multiplier (0 = top-down, 1 = default, 1.5 = more horizon).</summary>
		public float cameraTilt = 1f;
		/// <summary>Cinematic zoom multiplier (lower = closer).</summary>
		public float cameraZoom = 1f;
		/// <summary>0 = north always up, 1 = travel direction always up.</summary>
		public float followHeading = 0.35f;
		/// <summary>Third person chase distance multiplier.</summary>
		public float chaseDistance = 1f;
		/// <summary>Slow drift/orbit while staying at a stop.</summary>
		public bool orbitAtStops = true;

		[Header("World")]
		public bool showCountryBorders = true;
		/// <summary>Blend in Sentinel-2 imagery in close-ups (downloads and caches tiles).</summary>
		public bool satelliteImagery = true;
		/// <summary>Optional centre of the closing overview; null frames all stops.</summary>
		public GeoPoint overviewCenter;
		/// <summary>Show the estimated distance travelled so far in the top panel.</summary>
		public bool showDistance;
		/// <summary>Sun direction relative to the camera (degrees). The globe is always lit from the viewer's side.</summary>
		public float sunAzimuth = -35f;
		public float sunElevation = 40f;
	}

	[System.Serializable]
	public class ExportSettings
	{
		[JsonConverter(typeof(StringEnumConverter))]
		public OutputOrientation orientation = OutputOrientation.Landscape;
		[JsonConverter(typeof(StringEnumConverter))]
		public OutputResolution resolution = OutputResolution.FullHD;
		public int fps = 30;
		[JsonConverter(typeof(StringEnumConverter))]
		public VideoFormat format = VideoFormat.MP4_H264;
		/// <summary>Constant rate factor (lower = better quality, bigger file). 18 is visually lossless for H.264.</summary>
		public int quality = 18;
		/// <summary>Output folder (empty = default export folder).</summary>
		public string outputFolder = "";
		/// <summary>File name without extension (empty = generated from the title and settings).</summary>
		public string fileName = "";
		/// <summary>Legacy setting, ignored. Executables are selected by the host, never by an imported project.</summary>
		[JsonIgnore] public string ffmpegPath = "";
		/// <summary>Optional audio file to mux into the video (trimmed to video length).</summary>
		public string audioFile = "";

		public Vector2Int GetSize()
		{
			int shortSide = resolution == OutputResolution.UltraHD4K ? 2160 : 1080;
			int longSide = resolution == OutputResolution.UltraHD4K ? 3840 : 1920;
			return orientation == OutputOrientation.Landscape ? new Vector2Int(longSide, shortSide) : new Vector2Int(shortSide, longSide);
		}
	}

	/// <summary>Everything needed to render a travel animation. Saved as JSON (*.travel.json).</summary>
	[System.Serializable]
	public class TravelProject
	{
		public int version = 1;
		public string title = "My Journey";
		public List<RouteStop> stops = new List<RouteStop>();
		public List<RouteLeg> legs = new List<RouteLeg>();
		public StyleSettings style = new StyleSettings();
		public ExportSettings export = new ExportSettings();

		static JsonSerializerSettings JsonSettings => new JsonSerializerSettings
		{
			Formatting = Formatting.Indented,
			NullValueHandling = NullValueHandling.Ignore,
			ObjectCreationHandling = ObjectCreationHandling.Replace,
			MissingMemberHandling = MissingMemberHandling.Ignore,
		};

		public string ToJson() => JsonConvert.SerializeObject(this, JsonSettings);

		public static TravelProject FromJson(string json)
		{
			var p = JsonConvert.DeserializeObject<TravelProject>(json, JsonSettings);
			p.Validate();
			return p;
		}

		public TravelProject Clone() => FromJson(ToJson());

		/// <summary>Make sure there is exactly one leg between each pair of stops and nothing is null.</summary>
		public void Validate()
		{
			if (stops == null) stops = new List<RouteStop>();
			if (legs == null) legs = new List<RouteLeg>();
			if (style == null) style = new StyleSettings();
			if (export == null) export = new ExportSettings();
			stops.RemoveAll(s => s == null);
			legs.RemoveAll(l => l == null);
			int wantedLegs = Mathf.Max(0, stops.Count - 1);
			while (legs.Count < wantedLegs)
			{
				legs.Add(new RouteLeg { mode = legs.Count > 0 ? legs[legs.Count - 1].mode : TransportMode.Plane });
			}
			if (legs.Count > wantedLegs)
			{
				legs.RemoveRange(wantedLegs, legs.Count - wantedLegs);
			}
			foreach (var l in legs)
			{
				if (l.path == null) l.path = new List<GeoPoint>();
				if (l.arcHeight <= 0) l.arcHeight = 1;
			}
			export.fps = Mathf.Clamp(export.fps, 12, 120);
			style.speed = Mathf.Max(0.05f, style.speed);
		}

		public void InsertStop(int index, RouteStop stop, TransportMode modeForNewLeg)
		{
			index = Mathf.Clamp(index, 0, stops.Count);
			stops.Insert(index, stop);
			if (stops.Count > 1)
			{
				int legIndex = Mathf.Clamp(index == stops.Count - 1 ? index - 1 : index, 0, legs.Count);
				legs.Insert(legIndex, new RouteLeg { mode = modeForNewLeg });
			}
			// Legs adjacent to the new stop have new endpoints, so cached geometry is stale
			InvalidateLegsAround(index);
			Validate();
		}

		public void RemoveStop(int index)
		{
			if (index < 0 || index >= stops.Count) return;
			stops.RemoveAt(index);
			if (legs.Count > 0)
			{
				legs.RemoveAt(Mathf.Clamp(index == 0 ? 0 : index - 1, 0, legs.Count - 1));
			}
			InvalidateLegsAround(index);
			Validate();
		}

		public void MoveStop(int index, int direction)
		{
			int other = index + direction;
			if (index < 0 || other < 0 || index >= stops.Count || other >= stops.Count) return;
			var tmp = stops[index];
			stops[index] = stops[other];
			stops[other] = tmp;
			InvalidateLegsAround(index);
			InvalidateLegsAround(other);
			Validate();
		}

		/// <summary>Clears cached (fetched) geometry of legs touching the given stop. Custom imported tracks are kept.</summary>
		public void InvalidateLegsAround(int stopIndex)
		{
			for (int i = stopIndex - 1; i <= stopIndex; i++)
			{
				if (i >= 0 && i < legs.Count && legs[i].pathSource != PathSource.Custom)
				{
					legs[i].path.Clear();
					legs[i].pathInfo = "";
				}
			}
		}
	}
}
