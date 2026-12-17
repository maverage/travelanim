using System.Collections.Generic;
using UnityEngine;

namespace TravelAnim
{
	/// <summary>
	/// Geographic helpers. Directions are unit vectors using the same convention as the game's GeoMaths:
	/// x = sin(lon) cos(lat), y = sin(lat), z = -cos(lon) cos(lat).
	/// </summary>
	public static class GeoUtil
	{
		public const double EarthRadiusKm = 6371.0;

		public static Vector3 ToDirection(double latDeg, double lonDeg)
		{
			double lat = latDeg * Mathf.Deg2Rad;
			double lon = lonDeg * Mathf.Deg2Rad;
			double r = System.Math.Cos(lat);
			return new Vector3((float)(System.Math.Sin(lon) * r), (float)System.Math.Sin(lat), (float)(-System.Math.Cos(lon) * r));
		}

		public static Vector3 ToDirection(GeoPoint p) => ToDirection(p.lat, p.lon);

		public static GeoPoint ToGeo(Vector3 dir)
		{
			dir.Normalize();
			double lat = System.Math.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * Mathf.Rad2Deg;
			double lon = System.Math.Atan2(dir.x, -dir.z) * Mathf.Rad2Deg;
			return new GeoPoint(lat, lon);
		}

		/// <summary>Angle between two unit directions in radians (numerically stable for small angles).</summary>
		public static float Angle(Vector3 a, Vector3 b)
		{
			return Mathf.Atan2(Vector3.Cross(a, b).magnitude, Vector3.Dot(a, b));
		}

		public static double DistanceKm(GeoPoint a, GeoPoint b) => Angle(ToDirection(a), ToDirection(b)) * EarthRadiusKm;

		/// <summary>Spherical interpolation between unit vectors (handles near-identical and antipodal inputs).</summary>
		public static Vector3 Slerp(Vector3 a, Vector3 b, float t)
		{
			float angle = Angle(a, b);
			if (angle < 1e-6f)
			{
				return Vector3.Lerp(a, b, t).normalized;
			}
			if (Mathf.PI - angle < 1e-4f)
			{
				// Antipodal: pick any perpendicular axis
				Vector3 axis = Vector3.Cross(a, Mathf.Abs(a.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
				return Quaternion.AngleAxis(angle * t * Mathf.Rad2Deg, axis) * a;
			}
			float s = Mathf.Sin(angle);
			float wa = Mathf.Sin((1 - t) * angle) / s;
			float wb = Mathf.Sin(t * angle) / s;
			return (a * wa + b * wb).normalized;
		}

		/// <summary>Local tangent frame at a point on the sphere.</summary>
		public static void TangentFrame(Vector3 dir, out Vector3 north, out Vector3 east)
		{
			Vector3 up = dir.normalized;
			// east = up x pole, north = east x up (= pole projected onto the tangent plane)
			east = Vector3.Cross(up, Vector3.up);
			if (east.sqrMagnitude < 1e-8f)
			{
				// At the poles, pick an arbitrary (but stable) east
				east = Vector3.Cross(up, Vector3.forward);
			}
			east.Normalize();
			north = Vector3.Cross(east, up).normalized;
		}

		/// <summary>Bearing (degrees clockwise from north) of a tangent vector at a point.</summary>
		public static float Bearing(Vector3 at, Vector3 tangent)
		{
			TangentFrame(at, out Vector3 north, out Vector3 east);
			return Mathf.Atan2(Vector3.Dot(tangent, east), Vector3.Dot(tangent, north)) * Mathf.Rad2Deg;
		}

		/// <summary>Tangent vector at 'at' with the given bearing.</summary>
		public static Vector3 TangentFromBearing(Vector3 at, float bearingDeg)
		{
			TangentFrame(at, out Vector3 north, out Vector3 east);
			float r = bearingDeg * Mathf.Deg2Rad;
			return (north * Mathf.Cos(r) + east * Mathf.Sin(r)).normalized;
		}

		/// <summary>Points along the great circle from a to b, with no segment longer than maxStepDeg.</summary>
		public static List<Vector3> GreatCircle(Vector3 a, Vector3 b, float maxStepDeg)
		{
			float angle = Angle(a, b) * Mathf.Rad2Deg;
			int n = Mathf.Max(1, Mathf.CeilToInt(angle / Mathf.Max(0.01f, maxStepDeg)));
			var pts = new List<Vector3>(n + 1);
			for (int i = 0; i <= n; i++)
			{
				pts.Add(Slerp(a, b, i / (float)n));
			}
			return pts;
		}

		/// <summary>Inserts points so that no segment is longer than maxStepDeg.</summary>
		public static List<Vector3> Densify(IList<Vector3> pts, float maxStepDeg)
		{
			var result = new List<Vector3>();
			if (pts.Count == 0) return result;
			result.Add(pts[0]);
			for (int i = 1; i < pts.Count; i++)
			{
				float angle = Angle(pts[i - 1], pts[i]) * Mathf.Rad2Deg;
				int n = Mathf.Max(1, Mathf.CeilToInt(angle / maxStepDeg));
				for (int j = 1; j <= n; j++)
				{
					result.Add(Slerp(pts[i - 1], pts[i], j / (float)n));
				}
			}
			return result;
		}

		/// <summary>Removes consecutive points that are (almost) identical.</summary>
		public static List<Vector3> RemoveDuplicates(IList<Vector3> pts, float minStepDeg = 0.0005f)
		{
			var result = new List<Vector3>(pts.Count);
			float minRad = minStepDeg * Mathf.Deg2Rad;
			foreach (var p in pts)
			{
				if (result.Count == 0 || Angle(result[result.Count - 1], p) > minRad)
				{
					result.Add(p);
				}
			}
			if (result.Count == 1 && pts.Count > 1)
			{
				result.Add(pts[pts.Count - 1]);
			}
			return result;
		}

		/// <summary>Douglas-Peucker simplification on the sphere (tolerance in degrees).</summary>
		public static List<Vector3> Simplify(IList<Vector3> pts, float toleranceDeg)
		{
			if (pts.Count < 3) return new List<Vector3>(pts);
			var keep = new bool[pts.Count];
			keep[0] = keep[pts.Count - 1] = true;
			float tol = toleranceDeg * Mathf.Deg2Rad;
			var stack = new Stack<Vector2Int>();
			stack.Push(new Vector2Int(0, pts.Count - 1));
			while (stack.Count > 0)
			{
				var range = stack.Pop();
				Vector3 a = pts[range.x];
				Vector3 b = pts[range.y];
				Vector3 n = Vector3.Cross(a, b);
				bool degenerate = n.sqrMagnitude < 1e-12f;
				n = degenerate ? Vector3.zero : n.normalized;
				float maxDst = -1;
				int maxIndex = -1;
				for (int i = range.x + 1; i < range.y; i++)
				{
					// Angular distance from the great circle through a and b
					float d = degenerate ? Angle(a, pts[i]) : Mathf.Abs(Mathf.Asin(Mathf.Clamp(Vector3.Dot(pts[i], n), -1, 1)));
					if (d > maxDst)
					{
						maxDst = d;
						maxIndex = i;
					}
				}
				if (maxIndex >= 0 && maxDst > tol)
				{
					keep[maxIndex] = true;
					stack.Push(new Vector2Int(range.x, maxIndex));
					stack.Push(new Vector2Int(maxIndex, range.y));
				}
			}
			var result = new List<Vector3>();
			for (int i = 0; i < pts.Count; i++)
			{
				if (keep[i]) result.Add(pts[i]);
			}
			return result;
		}

		/// <summary>Chaikin corner cutting on the sphere (keeps endpoints).</summary>
		public static List<Vector3> SmoothChaikin(IList<Vector3> pts, int iterations)
		{
			var current = new List<Vector3>(pts);
			for (int it = 0; it < iterations && current.Count > 2; it++)
			{
				var next = new List<Vector3>(current.Count * 2);
				next.Add(current[0]);
				for (int i = 0; i < current.Count - 1; i++)
				{
					Vector3 a = current[i];
					Vector3 b = current[i + 1];
					if (i > 0) next.Add(Slerp(a, b, 0.25f));
					if (i < current.Count - 2) next.Add(Slerp(a, b, 0.75f));
				}
				next.Add(current[current.Count - 1]);
				current = next;
			}
			return current;
		}

		/// <summary>Cumulative angular length (radians) along a polyline of directions.</summary>
		public static float[] CumulativeAngles(IList<Vector3> pts)
		{
			var cum = new float[pts.Count];
			for (int i = 1; i < pts.Count; i++)
			{
				cum[i] = cum[i - 1] + Angle(pts[i - 1], pts[i]);
			}
			return cum;
		}

		/// <summary>Finds the segment index and fraction for a given distance along a cumulative array.</summary>
		public static void Locate(float[] cumulative, float distance, out int index, out float frac)
		{
			int n = cumulative.Length;
			if (n < 2 || distance <= 0)
			{
				index = 0;
				frac = 0;
				return;
			}
			if (distance >= cumulative[n - 1])
			{
				index = n - 2;
				frac = 1;
				return;
			}
			int lo = 0, hi = n - 1;
			while (hi - lo > 1)
			{
				int mid = (lo + hi) >> 1;
				if (cumulative[mid] <= distance) lo = mid; else hi = mid;
			}
			index = lo;
			float seg = cumulative[lo + 1] - cumulative[lo];
			frac = seg > 1e-9f ? (distance - cumulative[lo]) / seg : 0;
		}

		/// <summary>Smallest spherical cap (approximate) containing all directions: returns centre and angular radius in radians.</summary>
		public static void BoundingCap(IList<Vector3> dirs, out Vector3 centre, out float radius)
		{
			centre = Vector3.zero;
			if (dirs.Count == 0)
			{
				centre = Vector3.forward;
				radius = 0;
				return;
			}
			foreach (var d in dirs) centre += d;
			if (centre.sqrMagnitude < 1e-6f) centre = dirs[0];
			centre.Normalize();
			// A few iterations of moving the centre towards the farthest point (Badoiu-Clarkson style)
			for (int it = 0; it < 60; it++)
			{
				float maxA = -1;
				Vector3 far = centre;
				foreach (var d in dirs)
				{
					float a = Angle(centre, d);
					if (a > maxA)
					{
						maxA = a;
						far = d;
					}
				}
				centre = Slerp(centre, far, 1f / (it + 2));
			}
			radius = 0;
			foreach (var d in dirs) radius = Mathf.Max(radius, Angle(centre, d));
		}

		public static float WrapAngle(float deg)
		{
			deg %= 360f;
			if (deg > 180) deg -= 360;
			if (deg < -180) deg += 360;
			return deg;
		}

		public static string FormatCoordinate(double lat, double lon)
		{
			return $"{System.Math.Abs(lat):0.000}°{(lat >= 0 ? "N" : "S")} {System.Math.Abs(lon):0.000}°{(lon >= 0 ? "E" : "W")}";
		}
	}
}
