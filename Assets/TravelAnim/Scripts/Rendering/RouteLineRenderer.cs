using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TravelAnim
{
	sealed class RouteLineRenderer
	{
		readonly Mesh mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
		readonly Material material;
		readonly List<Vector3> vertices = new List<Vector3>();
		readonly List<Vector2> uv = new List<Vector2>();
		readonly List<Color> colors = new List<Color>();
		readonly List<int> indices = new List<int>();

		public RouteLineRenderer(Transform parent)
		{
			var obj = new GameObject("Journey") { layer = OutputTarget.Layer };
			obj.transform.SetParent(parent, false);
			obj.AddComponent<MeshFilter>().sharedMesh = mesh;
			mesh.MarkDynamic();
			material = new Material(Resources.Load<Shader>("TravelAnim/Shaders/RouteLine"));
			var renderer = obj.AddComponent<MeshRenderer>();
			renderer.sharedMaterial = material;
			renderer.shadowCastingMode = ShadowCastingMode.Off;
		}

		public void Draw(Camera cam, RoutePlan plan, FrameState state)
		{
			vertices.Clear();
			indices.Clear();
			colors.Clear();
			uv.Clear();
			var style = plan.project.style;
			float pixel = Mathf.Min(cam.pixelWidth, cam.pixelHeight) / 1080f;
			ColorUtility.TryParseHtmlString(style.outlineColor, out Color edge);
			edge.a *= style.outlineOpacity;
			foreach (var leg in plan.legs)
			{
				float reveal = state.legReveal[leg.index];
				if (leg.totalAngle <= 0 || (reveal <= 0 && !style.showUpcomingRoute)) continue;
				float dash = 0;
				Vector3 previous = default;
				bool connected = false;
				Vector3 previousNormal = default;
				int previousEdge = -1, previousCore = -1;
				void Point(Vector3 world, float alpha)
				{
					Vector3 screen = cam.WorldToScreenPoint(world);
					if (screen.z <= cam.nearClipPlane || !OutputTarget.Visible(cam, world, plan.worldRadius))
					{
						connected = false;
						previousCore = previousEdge = -1;
						return;
					}
					if (connected)
					{
						Vector2 delta = screen - previous;
						float length = delta.magnitude;
						if (length < .01f) return;
						Vector3 normal = new Vector3(-delta.y, delta.x, 0) * (pixel / length);
						float end = dash + length / (24 * pixel);
						// Both segments share a screen-space miter. Limit its reach on hairpins.
						Vector3 join = (previousNormal + normal).normalized;
						float cosine = Vector3.Dot(join, normal) / pixel;
						join = cosine > .001f ? join * (pixel / Mathf.Max(.5f, cosine)) : normal;
						int Strip(float width, Color color, int last)
						{
							color.a *= alpha;
							int first = vertices.Count;
							Vector3 offset = normal * (width * .5f);
							Vector3 start = last < 0 ? offset : join * (width * .5f);
							Vector3 left = cam.ScreenToWorldPoint(previous - start);
							Vector3 right = cam.ScreenToWorldPoint(previous + start);
							if (last >= 0)
							{
								vertices[last] = left;
								vertices[last + 1] = right;
							}
							vertices.Add(left);
							vertices.Add(right);
							vertices.Add(cam.ScreenToWorldPoint(screen - offset));
							vertices.Add(cam.ScreenToWorldPoint(screen + offset));
							for (int j = 0; j < 4; j++)
							{
								colors.Add(color);
								uv.Add(new Vector2(j < 2 ? dash : end, leg.dashed ? 1 : 0));
							}
							indices.Add(first); indices.Add(first + 1); indices.Add(first + 2);
							indices.Add(first + 2); indices.Add(first + 1); indices.Add(first + 3);
							return first + 2;
						}
						if (style.outlineWidth > 0) previousEdge = Strip(style.lineWidth + style.outlineWidth * 2, edge, previousEdge);
						previousCore = Strip(style.lineWidth, leg.color, previousCore);
						previousNormal = normal;
						dash = end;
					}
					connected = true;
					previous = screen;
				}

				for (int i = 0; i < leg.dirs.Length; i++)
				{
					float p = leg.cumAngle[i] / leg.totalAngle;
					if (p > reveal)
					{
						if (i > 0 && leg.cumAngle[i - 1] / leg.totalAngle < reveal)
							Point(leg.Position(reveal, .025f), 1);
						if (!style.showUpcomingRoute) break;
					}
					Point(leg.PointPosition(i, .025f), p > reveal ? style.upcomingRouteOpacity : 1);
				}
			}
			mesh.Clear();
			mesh.SetVertices(vertices);
			mesh.SetUVs(0, uv);
			mesh.SetColors(colors);
			mesh.SetTriangles(indices, 0);
		}

		public void Dispose()
		{
			Object.Destroy(mesh);
			Object.Destroy(material);
		}
	}
}
