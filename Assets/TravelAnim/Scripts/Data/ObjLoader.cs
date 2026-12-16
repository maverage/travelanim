using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace TravelAnim
{
	/// <summary>Parsed OBJ geometry (already converted to Unity's left handed coordinates).</summary>
	public class ObjMeshData
	{
		public readonly List<Vector3> positions = new List<Vector3>();
		public readonly List<Vector3> normals = new List<Vector3>();
		public readonly List<Vector2> uvs = new List<Vector2>();
		public readonly List<List<int>> submeshes = new List<List<int>>();
		public readonly List<string> materialNames = new List<string>();
		public bool hasNormals;
		public string materialLibrary;
		public int VertexCount => positions.Count;
	}

	public class ObjMaterial
	{
		public string name;
		public Color diffuse = Color.white;
		public string diffuseTexture;
	}

	/// <summary>
	/// Minimal Wavefront OBJ/MTL loader so that vehicle models can be loaded at runtime from StreamingAssets
	/// (and users can add their own models without the Unity editor).
	/// Parsing is thread safe; mesh creation must happen on the main thread.
	/// </summary>
	public static class ObjLoader
	{
		static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

		struct VertexKey : System.IEquatable<VertexKey>
		{
			public int v, t, n;
			public bool Equals(VertexKey o) => v == o.v && t == o.t && n == o.n;
			public override bool Equals(object obj) => obj is VertexKey o && Equals(o);
			public override int GetHashCode() => (v * 73856093) ^ (t * 19349663) ^ (n * 83492791);
		}

		static float P(string s) => float.Parse(s, NumberStyles.Float, Ci);

		public static ObjMeshData Parse(string text)
		{
			var srcPos = new List<Vector3>();
			var srcNrm = new List<Vector3>();
			var srcUv = new List<Vector2>();
			var data = new ObjMeshData();
			var map = new Dictionary<VertexKey, int>();
			var materialIndex = new Dictionary<string, int>();
			List<int> current = null;
			bool anyNormals = true;

			List<int> GetSubmesh(string mat)
			{
				if (!materialIndex.TryGetValue(mat, out int idx))
				{
					idx = data.submeshes.Count;
					materialIndex[mat] = idx;
					data.submeshes.Add(new List<int>());
					data.materialNames.Add(mat);
				}
				return data.submeshes[idx];
			}

			var faceVerts = new List<int>(8);
			foreach (string rawLine in text.Split('\n'))
			{
				string line = rawLine.Trim();
				if (line.Length < 2 || line[0] == '#') continue;
				string[] p = line.Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries);
				switch (p[0])
				{
					case "v":
						// OBJ is right handed, Unity left handed: mirror X
						srcPos.Add(new Vector3(-P(p[1]), P(p[2]), P(p[3])));
						break;
					case "vn":
						srcNrm.Add(new Vector3(-P(p[1]), P(p[2]), P(p[3])));
						break;
					case "vt":
						srcUv.Add(new Vector2(P(p[1]), p.Length > 2 ? P(p[2]) : 0));
						break;
					case "mtllib":
						data.materialLibrary = line.Substring(7).Trim();
						break;
					case "usemtl":
						current = GetSubmesh(p.Length > 1 ? line.Substring(7).Trim() : "default");
						break;
					case "f":
						if (current == null) current = GetSubmesh("default");
						faceVerts.Clear();
						for (int i = 1; i < p.Length; i++)
						{
							string[] idx = p[i].Split('/');
							int vi = ParseIndex(idx[0], srcPos.Count);
							int ti = idx.Length > 1 && idx[1].Length > 0 ? ParseIndex(idx[1], srcUv.Count) : -1;
							int ni = idx.Length > 2 && idx[2].Length > 0 ? ParseIndex(idx[2], srcNrm.Count) : -1;
							if (ni < 0) anyNormals = false;
							var key = new VertexKey { v = vi, t = ti, n = ni };
							if (!map.TryGetValue(key, out int vertexIndex))
							{
								vertexIndex = data.positions.Count;
								map[key] = vertexIndex;
								data.positions.Add(vi >= 0 && vi < srcPos.Count ? srcPos[vi] : Vector3.zero);
								data.uvs.Add(ti >= 0 && ti < srcUv.Count ? srcUv[ti] : Vector2.zero);
								data.normals.Add(ni >= 0 && ni < srcNrm.Count ? srcNrm[ni] : Vector3.up);
							}
							faceVerts.Add(vertexIndex);
						}
						// Fan triangulation; winding reversed because of the X mirror
						for (int i = 1; i + 1 < faceVerts.Count; i++)
						{
							current.Add(faceVerts[0]);
							current.Add(faceVerts[i + 1]);
							current.Add(faceVerts[i]);
						}
						break;
				}
			}
			data.hasNormals = anyNormals && srcNrm.Count > 0;
			return data;
		}

		static int ParseIndex(string s, int count)
		{
			int i = int.Parse(s, Ci);
			return i < 0 ? count + i : i - 1;
		}

		public static Dictionary<string, ObjMaterial> ParseMtl(string text)
		{
			var result = new Dictionary<string, ObjMaterial>();
			ObjMaterial current = null;
			if (string.IsNullOrEmpty(text)) return result;
			foreach (string rawLine in text.Split('\n'))
			{
				string line = rawLine.Trim();
				if (line.Length == 0 || line[0] == '#') continue;
				string[] p = line.Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries);
				switch (p[0])
				{
					case "newmtl":
						current = new ObjMaterial { name = line.Substring(6).Trim() };
						result[current.name] = current;
						break;
					case "Kd":
						if (current != null && p.Length >= 4) current.diffuse = new Color(P(p[1]), P(p[2]), P(p[3]), 1);
						break;
					case "map_Kd":
						if (current != null) current.diffuseTexture = p[p.Length - 1];
						break;
				}
			}
			return result;
		}

		public static Mesh BuildMesh(ObjMeshData data, string name)
		{
			var mesh = new Mesh { name = name };
			if (data.VertexCount > 65000) mesh.indexFormat = IndexFormat.UInt32;
			mesh.SetVertices(data.positions);
			mesh.SetUVs(0, data.uvs);
			mesh.subMeshCount = data.submeshes.Count;
			for (int i = 0; i < data.submeshes.Count; i++)
			{
				mesh.SetTriangles(data.submeshes[i], i, false);
			}
			if (data.hasNormals) mesh.SetNormals(data.normals);
			else mesh.RecalculateNormals();
			mesh.RecalculateBounds();
			return mesh;
		}
	}
}
