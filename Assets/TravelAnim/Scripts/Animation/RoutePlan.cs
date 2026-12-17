using System.Collections.Generic;
using UnityEngine;

namespace TravelAnim
{
	/// <summary>Precomputed geometry of one leg.</summary>
	public class LegPlan
	{
		public int index;
		public RouteLeg leg;
		public TransportMode mode;
		public VehicleDef vehicle;
		public Vector3[] dirs;
		public float[] cumAngle;
		public float[] baseRadius;
		public float totalAngle;
		public float km;
		/// <summary>Peak altitude of flight arcs in world units (0 for ground legs).</summary>
		public float arcHeight;
		public bool air;
		public bool dashed;
		public Color color;
		public float duration;
		public float startTime;
		public float EndTime => startTime + duration;
		public string warning;

		public Vector3 StartDir => dirs[0];
		public Vector3 EndDir => dirs[dirs.Length - 1];

		public void Locate(float p, out int i, out float f)
		{
			GeoUtil.Locate(cumAngle, Mathf.Clamp01(p) * totalAngle, out i, out f);
		}

		public Vector3 Direction(float p)
		{
			if (dirs.Length == 1) return dirs[0];
			Locate(p, out int i, out float f);
			return GeoUtil.Slerp(dirs[i], dirs[i + 1], f);
		}

		public float BaseRadius(float p)
		{
			if (dirs.Length == 1) return baseRadius[0];
			Locate(p, out int i, out float f);
			return Mathf.Lerp(baseRadius[i], baseRadius[i + 1], f);
		}

		public float Altitude(float p)
		{
			if (!air) return 0;
			p = Mathf.Clamp01(p);
			return arcHeight * Mathf.Sin(Mathf.PI * p);
		}

		/// <summary>World position at distance fraction p, with an extra lift above the surface.</summary>
		public Vector3 Position(float p, float lift)
		{
			return Direction(p) * (BaseRadius(p) + Altitude(p) + lift);
		}

		public Vector3 PointPosition(int i, float lift)
		{
			float p = totalAngle > 0 ? cumAngle[i] / totalAngle : 0;
			return dirs[i] * (baseRadius[i] + Altitude(p) + lift);
		}

		/// <summary>Distance fraction corresponding to moving a world distance back along the path (used for train cars).</summary>
		public float OffsetProgress(float p, float worldDistance, float worldRadius)
		{
			if (totalAngle <= 0) return p;
			return p - worldDistance / worldRadius / totalAngle;
		}
	}

	public class TimelineSegment
	{
		public SegmentType type;
		public float start;
		public float duration;
		public int stopIndex = -1;
		public int legIndex = -1;
		public float End => start + duration;
	}

	/// <summary>State of the animation at a point in time.</summary>
	public class FrameState
	{
		public float time;
		public TimelineSegment segment;
		public float segmentT;
		/// <summary>Leg whose vehicle is shown (-1 = none).</summary>
		public int vehicleLeg = -1;
		public float vehicleProgress;
		/// <summary>0..1, used to pop vehicles in and out at stops.</summary>
		public float vehicleScale;
		public float[] legReveal;
	}

	/// <summary>
	/// A travel project turned into renderable geometry and a timeline. Evaluate(t) is a pure function of time,
	/// so scrubbing in the preview and offline rendering produce identical frames.
	/// </summary>
	public class RoutePlan
	{
		public readonly TravelProject project;
		public readonly List<LegPlan> legs = new List<LegPlan>();
		public readonly List<Vector3> stopDirs = new List<Vector3>();
		public readonly List<float> stopRadius = new List<float>();
		public readonly List<TimelineSegment> segments = new List<TimelineSegment>();
		public readonly List<float> labelAppear = new List<float>();
		public readonly List<float> labelDisappear = new List<float>();
		public readonly float worldRadius;
		public float Duration { get; private set; }
		public readonly List<string> warnings = new List<string>();

		public bool IsEmpty => stopDirs.Count == 0;

		public const float GroundLineStepDeg = 0.05f;
		public const float AirLineStepDeg = 0.2f;

		public RoutePlan(TravelProject project, WorldData world, SeaRouter seaRouter, VehicleLibrary vehicles)
		{
			this.project = project;
			worldRadius = world != null ? world.worldRadius : 150;
			var style = project.style;

			foreach (var s in project.stops)
			{
				Vector3 d = GeoUtil.ToDirection(s.lat, s.lon);
				stopDirs.Add(d);
				stopRadius.Add(world != null ? world.SurfaceRadius(d) : worldRadius);
			}

			ColorUtility.TryParseHtmlString(style.lineColor, out Color defaultColor);
			for (int i = 0; i < project.legs.Count && i + 1 < project.stops.Count; i++)
			{
				var leg = project.legs[i];
				var lp = new LegPlan { index = i, leg = leg, mode = leg.mode, air = TransportModeInfo.IsAir(leg.mode) };
				lp.vehicle = vehicles?.Get(leg.vehicleId, leg.mode);
				lp.color = defaultColor;
				if (!string.IsNullOrEmpty(leg.lineColor) && ColorUtility.TryParseHtmlString(leg.lineColor, out Color c)) lp.color = c;
				lp.dashed = style.dashedSeaAndWalk && (leg.mode == TransportMode.Ship || leg.mode == TransportMode.Walk);

				var pts = BuildPath(leg, project.stops[i], project.stops[i + 1], world, seaRouter, out lp.warning);
				pts = GeoUtil.RemoveDuplicates(pts);
				// Even a short hop needs intermediate vertices to draw the arc.
				float step = lp.air ? Mathf.Clamp(PathAngle(pts) * Mathf.Rad2Deg / 48, .001f, AirLineStepDeg) : GroundLineStepDeg;
				pts = GeoUtil.Densify(pts, step);
				lp.dirs = pts.ToArray();
				lp.cumAngle = GeoUtil.CumulativeAngles(pts);
				lp.totalAngle = lp.cumAngle[lp.cumAngle.Length - 1];
				lp.km = lp.totalAngle * (float)GeoUtil.EarthRadiusKm;
				lp.baseRadius = new float[pts.Count];
				for (int k = 0; k < pts.Count; k++)
				{
					float r = world != null ? world.SurfaceRadius(pts[k]) : worldRadius;
					if (leg.mode == TransportMode.Ship) r = worldRadius + (world != null && world.IsLand(pts[k]) ? (r - worldRadius) : 0);
					lp.baseRadius[k] = r;
				}
				if (lp.air && lp.totalAngle > 0)
				{
					// Flights to/from airports: arc between the two surface points
					float factor = leg.mode == TransportMode.Plane ? 0.2f : 0.08f;
					float max = leg.mode == TransportMode.Plane ? 55f : 6f;
					lp.arcHeight = Mathf.Clamp(lp.totalAngle * worldRadius * factor, 0.35f, max) * Mathf.Max(0.05f, leg.arcHeight);
				}

				lp.duration = leg.duration > 0 ? leg.duration : AutoDuration(lp.km, leg.mode, style.speed);
				if (!string.IsNullOrEmpty(lp.warning)) warnings.Add($"Leg {i + 1}: {lp.warning}");
				legs.Add(lp);
			}

			BuildTimeline();
		}

		static float PathAngle(List<Vector3> points)
		{
			float angle = 0;
			for (int i = 1; i < points.Count; i++) angle += GeoUtil.Angle(points[i - 1], points[i]);
			return angle;
		}

		public static float AutoDuration(float km, TransportMode mode, float speed)
		{
			float d = (1.2f + 1.55f * Mathf.Log10(1 + km)) * TransportModeInfo.DurationFactor(mode);
			return Mathf.Clamp(d / Mathf.Max(0.05f, speed), 1.5f, 16f);
		}

		static List<Vector3> BuildPath(RouteLeg leg, RouteStop from, RouteStop to, WorldData world, SeaRouter seaRouter, out string warning)
		{
			warning = null;
			Vector3 a = GeoUtil.ToDirection(from.lat, from.lon);
			Vector3 b = GeoUtil.ToDirection(to.lat, to.lon);
			PathSource source = leg.pathSource;
			bool hasPath = leg.path != null && leg.path.Count >= 2;

			if (source == PathSource.Auto)
			{
				if (hasPath && !TransportModeInfo.IsAir(leg.mode)) source = PathSource.Custom;
				else if (TransportModeInfo.IsAir(leg.mode)) source = PathSource.Straight;
				else if (TransportModeInfo.IsWater(leg.mode)) source = PathSource.Sea;
				else if (TransportModeInfo.UsesRoads(leg.mode)) source = PathSource.Road;
				else source = PathSource.Straight;
			}

			switch (source)
			{
				case PathSource.Road:
				case PathSource.Custom:
					if (hasPath)
					{
						var pts = new List<Vector3>(leg.path.Count + 2);
						foreach (var g in leg.path) pts.Add(GeoUtil.ToDirection(g));
						// Connect the track to the stops if it doesn't start/end exactly there
						if (GeoUtil.Angle(pts[0], a) > 0.2f / 6371f) pts.Insert(0, a);
						if (GeoUtil.Angle(pts[pts.Count - 1], b) > 0.2f / 6371f) pts.Add(b);
						return pts;
					}
					if (source == PathSource.Road) warning = "road route not fetched yet (straight line used)";
					else warning = "no custom track imported (straight line used)";
					return GeoUtil.GreatCircle(a, b, 0.5f);
				case PathSource.Sea:
					if (seaRouter != null)
					{
						var sea = seaRouter.FindRoute(a, b);
						if (sea != null && sea.Count >= 2) return sea;
						warning = "no sea route found (straight line used)";
					}
					else warning = "land mask unavailable (straight line used)";
					return GeoUtil.GreatCircle(a, b, 0.5f);
				default:
					return GeoUtil.GreatCircle(a, b, 0.5f);
			}
		}

		void BuildTimeline()
		{
			var style = project.style;
			float t = 0;
			segments.Clear();
			labelAppear.Clear();
			labelDisappear.Clear();
			if (stopDirs.Count == 0)
			{
				Duration = 0;
				return;
			}

			segments.Add(new TimelineSegment { type = SegmentType.Intro, start = t, duration = Mathf.Max(0.5f, style.introDuration), stopIndex = 0 });
			t += segments[segments.Count - 1].duration;

			for (int i = 0; i < stopDirs.Count; i++)
			{
				float stay = project.stops[i].stayDuration >= 0 ? project.stops[i].stayDuration : style.stayDuration;
				stay = Mathf.Max(0.3f, stay);
				segments.Add(new TimelineSegment { type = SegmentType.Stay, start = t, duration = stay, stopIndex = i });
				t += stay;
				if (i < legs.Count)
				{
					legs[i].startTime = t;
					segments.Add(new TimelineSegment { type = SegmentType.Travel, start = t, duration = legs[i].duration, legIndex = i, stopIndex = i });
					t += legs[i].duration;
				}
			}
			segments.Add(new TimelineSegment { type = SegmentType.Outro, start = t, duration = Mathf.Max(0.5f, style.outroDuration), stopIndex = stopDirs.Count - 1 });
			t += segments[segments.Count - 1].duration;
			Duration = t;

			// Label timing: appear shortly before arriving, disappear shortly after leaving
			for (int i = 0; i < stopDirs.Count; i++)
			{
				var stay = segments.Find(s => s.type == SegmentType.Stay && s.stopIndex == i);
				float appear = i == 0 ? Mathf.Max(0, stay.start - 0.8f) : stay.start - 0.3f;
				float disappear = float.MaxValue;
				if (!style.keepVisitedLabels && i < legs.Count)
				{
					disappear = legs[i].startTime + Mathf.Min(1.2f, legs[i].duration * 0.3f);
				}
				labelAppear.Add(appear);
				labelDisappear.Add(disappear);
			}
		}

		public TimelineSegment SegmentAt(float t)
		{
			if (segments.Count == 0) return null;
			if (t <= 0) return segments[0];
			for (int i = 0; i < segments.Count; i++)
			{
				if (t < segments[i].End) return segments[i];
			}
			return segments[segments.Count - 1];
		}

		public int SegmentIndex(TimelineSegment seg) => segments.IndexOf(seg);

		/// <summary>Trapezoidal velocity profile: accelerate, cruise, decelerate. accel = fraction of time spent accelerating.</summary>
		public static float EaseTravel(float t, float accel = 0.18f)
		{
			t = Mathf.Clamp01(t);
			accel = Mathf.Clamp(accel, 0.001f, 0.5f);
			float vmax = 1f / (1f - accel);
			if (t < accel) return 0.5f * vmax * t * t / accel;
			if (t > 1 - accel)
			{
				float u = 1 - t;
				return 1 - 0.5f * vmax * u * u / accel;
			}
			return vmax * (t - accel * 0.5f);
		}

		public void Evaluate(float time, FrameState state)
		{
			state.time = time;
			state.vehicleProgress = state.segmentT = 0;
			if (state.legReveal == null || state.legReveal.Length != legs.Count) state.legReveal = new float[legs.Count];
			var seg = SegmentAt(time);
			state.segment = seg;
			state.vehicleLeg = -1;
			state.vehicleScale = 0;
			if (seg == null) return;
			float local = Mathf.Clamp(time - seg.start, 0, seg.duration);
			state.segmentT = seg.duration > 0 ? local / seg.duration : 1;

			int fullLegs = 0;
			switch (seg.type)
			{
				case SegmentType.Intro:
					fullLegs = 0;
					break;
				case SegmentType.Stay:
					fullLegs = seg.stopIndex;
					break;
				case SegmentType.Travel:
					fullLegs = seg.legIndex;
					break;
				case SegmentType.Outro:
					fullLegs = legs.Count;
					break;
			}
			for (int i = 0; i < legs.Count; i++) state.legReveal[i] = i < fullLegs ? 1 : 0;

			const float popTime = 0.35f;
			if (seg.type == SegmentType.Travel)
			{
				float p = EaseTravel(state.segmentT);
				state.legReveal[seg.legIndex] = p;
				state.vehicleLeg = seg.legIndex;
				state.vehicleProgress = p;
				state.vehicleScale = 1;
			}
			else if (seg.type == SegmentType.Stay)
			{
				int i = seg.stopIndex;
				float half = seg.duration * 0.5f;
				bool hasPrev = i > 0 && i - 1 < legs.Count;
				bool hasNext = i < legs.Count;
				if (hasPrev && (local < half || !hasNext))
				{
					state.vehicleLeg = i - 1;
					state.vehicleProgress = 1;
					float end = hasNext ? half : seg.duration;
					state.vehicleScale = 1 - Smooth01((local - (end - popTime)) / popTime);
					if (!hasNext) state.vehicleScale = Mathf.Max(state.vehicleScale, 0); // keep until the end when it is the last stop
					if (!hasNext) state.vehicleScale = 1;
				}
				else if (hasNext)
				{
					state.vehicleLeg = i;
					state.vehicleProgress = 0;
					float start = hasPrev ? half : half * 0.5f;
					state.vehicleScale = Smooth01((local - start) / popTime);
				}
			}
			else if (seg.type == SegmentType.Outro && legs.Count > 0)
			{
				// Arrived vehicle shrinks away as the camera pulls out
				state.vehicleLeg = legs.Count - 1;
				state.vehicleProgress = 1;
				state.vehicleScale = 1 - Smooth01(local / Mathf.Min(1f, seg.duration * 0.4f));
			}
			if (state.vehicleScale <= 0.001f) state.vehicleLeg = -1;
		}

		static float Smooth01(float x)
		{
			x = Mathf.Clamp01(x);
			return x * x * (3 - 2 * x);
		}

		/// <summary>All points of all stops and legs (for framing the whole route).</summary>
		public List<Vector3> AllPoints()
		{
			var pts = new List<Vector3>(stopDirs);
			foreach (var l in legs)
			{
				int step = Mathf.Max(1, l.dirs.Length / 64);
				for (int i = 0; i < l.dirs.Length; i += step) pts.Add(l.dirs[i]);
			}
			return pts;
		}
	}
}
