using System.Collections.Generic;
using UnityEngine;

namespace TravelAnim
{
	/// <summary>
	/// Finds routes over water (A* on a lat/lon grid built from the land mask), so ships and ferries don't cross land.
	/// Major canals and straits that are too narrow for the grid are carved in explicitly.
	/// </summary>
	public class SeaRouter
	{
		const float CellDeg = 0.25f;
		readonly int width;
		readonly int height;
		readonly bool[] blocked;
		readonly bool[] coastal;
		readonly Vector3[] cellDirs;
		readonly WorldData world;

		// Narrow passages (lat, lon pairs) that should always be navigable.
		static readonly double[][] Channels =
		{
			new double[] { 31.30, 32.31, 30.60, 32.33, 30.00, 32.56, 29.85, 32.57 }, // Suez Canal
			new double[] { 9.40, -79.92, 9.10, -79.68, 8.95, -79.55, 8.85, -79.50 }, // Panama Canal
			new double[] { 41.25, 29.13, 41.05, 29.03, 40.98, 28.98 }, // Bosporus
			new double[] { 40.45, 26.70, 40.20, 26.40, 40.00, 26.18 }, // Dardanelles
			new double[] { 35.95, -6.00, 35.97, -5.60, 36.00, -5.20 }, // Gibraltar
			new double[] { 38.30, 15.62, 38.05, 15.62 }, // Strait of Messina
			new double[] { 56.10, 12.65, 55.60, 12.75, 55.30, 12.80 }, // Øresund
			new double[] { 1.30, 103.40, 1.20, 103.80, 1.30, 104.30 }, // Singapore Strait
			new double[] { 54.40, 10.10, 54.10, 10.90 }, // Fehmarn / Kiel bay
			new double[] { 51.00, 1.40, 50.90, 1.60 }, // Dover
			new double[] { 40.60, 14.20, 40.55, 14.25 }, // Capri / Naples
			new double[] { -41.20, 174.40, -41.25, 174.10, -41.28, 174.02 }, // Tory Channel / Queen Charlotte Sound (Picton)
			new double[] { 50.10, -5.60, 50.00, -5.30 }, // Cornwall
			new double[] { 45.10, 13.60, 45.30, 13.50 }, // Istria
		};

		public SeaRouter(WorldData world)
		{
			this.world = world;
			width = Mathf.RoundToInt(360 / CellDeg);
			height = Mathf.RoundToInt(180 / CellDeg);
			blocked = new bool[width * height];
			for (int y = 0; y < height; y++)
			{
				float v = (y + 0.5f) / height;
				float lat = -90 + (y + 0.5f) * CellDeg;
				for (int x = 0; x < width; x++)
				{
					float u = (x + 0.5f) / width;
					blocked[y * width + x] = Mathf.Abs(lat) > 84 || world.IsLandUV(u, v);
				}
			}
			foreach (var c in Channels)
			{
				for (int i = 0; i + 3 < c.Length; i += 2)
				{
					CarveLine(c[i], c[i + 1], c[i + 2], c[i + 3]);
				}
			}

			cellDirs = new Vector3[width * height];
			coastal = new bool[width * height];
			for (int y = 0; y < height; y++)
			{
				for (int x = 0; x < width; x++)
				{
					int i = y * width + x;
					cellDirs[i] = GeoUtil.ToDirection(-90 + (y + 0.5) * CellDeg, -180 + (x + 0.5) * CellDeg);
					if (!blocked[i])
					{
						for (int dy = -1; dy <= 1 && !coastal[i]; dy++)
						{
							for (int dx = -1; dx <= 1; dx++)
							{
								if (Blocked(x + dx, y + dy))
								{
									coastal[i] = true;
									break;
								}
							}
						}
					}
				}
			}
		}

		void CarveLine(double lat0, double lon0, double lat1, double lon1)
		{
			Vector3 a = GeoUtil.ToDirection(lat0, lon0);
			Vector3 b = GeoUtil.ToDirection(lat1, lon1);
			foreach (var p in GeoUtil.GreatCircle(a, b, CellDeg * 0.3f))
			{
				ToCell(p, out int x, out int y);
				for (int dy = -1; dy <= 1; dy++)
				{
					for (int dx = -1; dx <= 1; dx++)
					{
						int yy = y + dy;
						if (yy < 0 || yy >= height) continue;
						blocked[yy * width + Wrap(x + dx)] = false;
					}
				}
			}
		}

		int Wrap(int x) => ((x % width) + width) % width;

		void ToCell(Vector3 dir, out int x, out int y)
		{
			var g = GeoUtil.ToGeo(dir);
			x = Wrap(Mathf.FloorToInt((float)((g.lon + 180) / CellDeg)));
			y = Mathf.Clamp(Mathf.FloorToInt((float)((g.lat + 90) / CellDeg)), 0, height - 1);
		}

		Vector3 CellDir(int x, int y)
		{
			return cellDirs[Mathf.Clamp(y, 0, height - 1) * width + Wrap(x)];
		}

		bool Blocked(int x, int y) => y < 0 || y >= height || blocked[y * width + Wrap(x)];

		bool FindNearestWater(int sx, int sy, out int wx, out int wy)
		{
			int maxR = Mathf.RoundToInt(6 / CellDeg);
			for (int r = 0; r <= maxR; r++)
			{
				float best = float.MaxValue;
				wx = wy = -1;
				for (int dy = -r; dy <= r; dy++)
				{
					for (int dx = -r; dx <= r; dx++)
					{
						if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue;
						int x = Wrap(sx + dx), y = sy + dy;
						if (!Blocked(x, y))
						{
							float d = dx * dx + dy * dy;
							if (d < best)
							{
								best = d;
								wx = x;
								wy = y;
							}
						}
					}
				}
				if (wx >= 0) return true;
			}
			wx = wy = -1;
			return false;
		}

		/// <summary>Returns a smooth water route between two points, or null if none was found.</summary>
		public List<Vector3> FindRoute(Vector3 from, Vector3 to)
		{
			ToCell(from, out int sx0, out int sy0);
			ToCell(to, out int gx0, out int gy0);
			if (!FindNearestWater(sx0, sy0, out int sx, out int sy) || !FindNearestWater(gx0, gy0, out int gx, out int gy))
			{
				return null;
			}

			var cells = AStar(sx, sy, gx, gy);
			if (cells == null) return null;

			var pts = new List<Vector3> { from };
			foreach (var c in cells) pts.Add(CellDir(c.x, c.y));
			pts.Add(to);

			pts = StringPull(pts);
			pts = GeoUtil.SmoothChaikin(pts, 3);
			return GeoUtil.Densify(pts, 0.25f);
		}

		List<Vector2Int> AStar(int sx, int sy, int gx, int gy)
		{
			int n = width * height;
			var gScore = new float[n];
			var cameFrom = new int[n];
			var closed = new bool[n];
			for (int i = 0; i < n; i++)
			{
				gScore[i] = float.MaxValue;
				cameFrom[i] = -1;
			}
			var open = new MinHeap();
			int start = sy * width + sx;
			int goal = gy * width + gx;
			Vector3 goalDir = CellDir(gx, gy);
			gScore[start] = 0;
			open.Push(start, GeoUtil.Angle(CellDir(sx, sy), goalDir));

			while (open.Count > 0)
			{
				int current = open.Pop();
				if (current == goal)
				{
					var path = new List<Vector2Int>();
					for (int c = current; c >= 0; c = cameFrom[c])
					{
						path.Add(new Vector2Int(c % width, c / width));
					}
					path.Reverse();
					return path;
				}
				if (closed[current]) continue;
				closed[current] = true;
				int cx = current % width;
				int cy = current / width;
				Vector3 cdir = cellDirs[current];
				float cg = gScore[current];
				for (int dy = -1; dy <= 1; dy++)
				{
					int ny = cy + dy;
					if (ny < 0 || ny >= height) continue;
					for (int dx = -1; dx <= 1; dx++)
					{
						if (dx == 0 && dy == 0) continue;
						int nx = Wrap(cx + dx);
						int ni = ny * width + nx;
						if (blocked[ni] || closed[ni]) continue;
						// Don't cut diagonally between two land cells
						if (dx != 0 && dy != 0 && Blocked(cx + dx, cy) && Blocked(cx, cy + dy)) continue;
						Vector3 ndir = cellDirs[ni];
						// Small penalty near the coast keeps routes in open water
						float penalty = coastal[ni] ? 1.3f : 1f;
						float tentative = cg + GeoUtil.Angle(cdir, ndir) * penalty;
						if (tentative < gScore[ni])
						{
							gScore[ni] = tentative;
							cameFrom[ni] = current;
							open.Push(ni, tentative + GeoUtil.Angle(ndir, goalDir));
						}
					}
				}
			}
			return null;
		}

		bool LineIsWater(Vector3 a, Vector3 b)
		{
			foreach (var p in GeoUtil.GreatCircle(a, b, CellDeg * 0.5f))
			{
				ToCell(p, out int x, out int y);
				if (Blocked(x, y)) return false;
			}
			return true;
		}

		// Removes unnecessary zig-zag points by skipping ahead while the direct line stays on water.
		List<Vector3> StringPull(List<Vector3> pts)
		{
			if (pts.Count <= 2) return pts;
			var result = new List<Vector3> { pts[0] };
			int anchor = 0;
			// The first/last points may lie on land (ports), so always keep the first water cell after them.
			int firstWater = 1;
			result.Add(pts[firstWater]);
			anchor = firstWater;
			int lastWater = pts.Count - 2;
			while (anchor < lastWater)
			{
				int next = anchor + 1;
				for (int j = lastWater; j > anchor + 1; j--)
				{
					if (LineIsWater(pts[anchor], pts[j]))
					{
						next = j;
						break;
					}
				}
				result.Add(pts[next]);
				anchor = next;
			}
			result.Add(pts[pts.Count - 1]);
			return result;
		}

		/// <summary>Binary min-heap of (index, priority).</summary>
		class MinHeap
		{
			readonly List<int> items = new List<int>();
			readonly List<float> priorities = new List<float>();
			public int Count => items.Count;

			public void Push(int item, float priority)
			{
				items.Add(item);
				priorities.Add(priority);
				int i = items.Count - 1;
				while (i > 0)
				{
					int parent = (i - 1) / 2;
					if (priorities[parent] <= priorities[i]) break;
					Swap(i, parent);
					i = parent;
				}
			}

			public int Pop()
			{
				int result = items[0];
				int last = items.Count - 1;
				items[0] = items[last];
				priorities[0] = priorities[last];
				items.RemoveAt(last);
				priorities.RemoveAt(last);
				int i = 0;
				while (true)
				{
					int l = 2 * i + 1, r = l + 1, smallest = i;
					if (l < items.Count && priorities[l] < priorities[smallest]) smallest = l;
					if (r < items.Count && priorities[r] < priorities[smallest]) smallest = r;
					if (smallest == i) break;
					Swap(i, smallest);
					i = smallest;
				}
				return result;
			}

			void Swap(int a, int b)
			{
				int ti = items[a]; items[a] = items[b]; items[b] = ti;
				float tp = priorities[a]; priorities[a] = priorities[b]; priorities[b] = tp;
			}
		}
	}
}
