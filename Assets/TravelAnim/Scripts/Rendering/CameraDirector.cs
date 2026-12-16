using UnityEngine;

namespace TravelAnim
{
	// All shots share the same endpoint at each cut. Only the time within the
	// current segment is needed, including after a backwards seek.
	sealed class CameraDirector
	{
		readonly RoutePlan plan;
		readonly Vector3 centre;
		readonly float overview;
		readonly float scale;
		const float Fov = 43;

		public CameraDirector(RoutePlan plan, float aspect)
		{
			this.plan = plan;
			float tan = Mathf.Tan(Fov * .5f * Mathf.Deg2Rad) * Mathf.Min(1, aspect);
			scale = 1 / tan;
			GeoUtil.BoundingCap(plan.AllPoints(), out centre, out _);
			overview = 24 * scale;
			foreach (var leg in plan.legs)
			{
				for (int i = 0; i < leg.dirs.Length; i++)
				{
					Vector3 point = leg.PointPosition(i, 0);
					// Fit both the projected offset and the depth of elevated arcs.
					float depth = Vector3.Dot(point, centre) - plan.worldRadius;
					overview = Mathf.Max(overview, depth + Vector3.Cross(point, centre).magnitude * scale * 1.24f);
				}
			}
		}

		public static Vector3 Forward(LegPlan leg, float p)
		{
			float step = Mathf.Clamp(.001f / Mathf.Max(.001f, leg.totalAngle), .0005f, .1f);
			Vector3 delta = leg.Direction(Mathf.Clamp01(p + step)) - leg.Direction(Mathf.Clamp01(p - step));
			Vector3 up = leg.Direction(p);
			Vector3 forward = Vector3.ProjectOnPlane(delta, up).normalized;
			return forward == Vector3.zero ? GeoUtil.TangentFromBearing(up, 0) : forward;
		}

		public void Apply(Camera camera, FrameState state, Light sun)
		{
			var style = plan.project.style;
			var segment = state.segment;
			bool chase = style.cameraMode == CameraMode.ThirdPerson;
			bool top = style.cameraMode == CameraMode.TopDown;
			float t = Mathf.SmoothStep(0, 1, state.segmentT);
			int stop = segment?.stopIndex ?? 0;
			Vector3 up = plan.IsEmpty ? Vector3.back : plan.stopDirs[stop];
			float radius = plan.IsEmpty ? plan.worldRadius : plan.stopRadius[stop];
			float close = (chase ? 5 * Mathf.Max(.5f, style.chaseDistance) : 6 * scale) * Mathf.Max(.4f, style.cameraZoom);
			float distance = close;
			float tilt = top ? 0 : chase ? 57 : 34;
			float heading = 0;
			float Heading(int index, float p)
			{
				if (top || index < 0 || index >= plan.legs.Count) return 0;
				var leg = plan.legs[index];
				float bearing = GeoUtil.Bearing(leg.Direction(p), Forward(leg, p));
				if (chase) return bearing;
				// Blend vectors so crossing due south does not jump from +180 to -180.
				Vector2 blended = Vector2.Lerp(Vector2.up, new Vector2(Mathf.Sin(bearing * Mathf.Deg2Rad),
					Mathf.Cos(bearing * Mathf.Deg2Rad)), style.followHeading);
				return Mathf.Atan2(blended.x, blended.y) * Mathf.Rad2Deg;
			}

			if (segment == null || segment.type == SegmentType.Intro || segment.type == SegmentType.Outro)
			{
				float wide = segment == null ? 1 : segment.type == SegmentType.Intro ? 1 - t : t;
				up = GeoUtil.Slerp(up, centre, wide);
				radius = Mathf.Lerp(radius, plan.worldRadius, wide);
				distance = Mathf.Lerp(close, overview, wide);
				tilt *= 1 - wide;
			}
			else if (segment.type == SegmentType.Stay)
			{
				heading = Mathf.LerpAngle(Heading(stop - 1, 1), Heading(stop, 0), t);
				if (!top && !chase && style.orbitAtStops) heading += 9 * Mathf.Sin(Mathf.PI * t);
			}
			else
			{
				var leg = plan.legs[segment.legIndex];
				float p = state.vehicleProgress;
				up = leg.Direction(p);
				radius = leg.BaseRadius(p) + leg.Altitude(p);
				heading = Heading(leg.index, p);
				if (!chase)
				{
					// Keep local transfers near the stop framing. Ramp up both the
					// pullback and tilt together as the route exceeds city scale.
					float localBlend = Mathf.SmoothStep(0, 1, leg.km / 100f);
					float pull = Mathf.Sin(Mathf.PI * p) * localBlend;
					float span = Mathf.Min(leg.totalAngle, Mathf.PI * .5f) * plan.worldRadius;
					distance += span * .66f * scale * pull * Mathf.Max(.4f, style.cameraZoom);
					if (!top) tilt = Mathf.Lerp(tilt, Mathf.Lerp(54, 8, span / 110), pull);
				}
			}

			Vector3 north = GeoUtil.TangentFromBearing(up, heading);
			float a = Mathf.Clamp(tilt * (chase ? 1 : style.cameraTilt), 0, 65) * Mathf.Deg2Rad;
			Vector3 back = up * Mathf.Cos(a) - north * Mathf.Sin(a);
			Vector3 pos = up * radius + back * distance;
			camera.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(-back, north));
			camera.fieldOfView = Fov;
			camera.farClipPlane = pos.magnitude + 165;
			float elevation = style.sunElevation * Mathf.Deg2Rad;
			Vector3 light = up * Mathf.Sin(elevation) + GeoUtil.TangentFromBearing(up, heading + style.sunAzimuth) * Mathf.Cos(elevation);
			sun.transform.SetPositionAndRotation(light * 10000, Quaternion.LookRotation(-light));
		}
	}
}
