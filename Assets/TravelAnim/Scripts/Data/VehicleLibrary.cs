using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using UnityEngine;

namespace TravelAnim
{
	[System.Serializable]
	public class VehiclePart
	{
		/// <summary>Model file name (without .obj) in StreamingAssets/TravelAnim/Vehicles, or "@walker" for the built-in walking figure.</summary>
		public string model;
		/// <summary>Rotate this part by 180° (e.g. the rear locomotive of a train).</summary>
		public bool reverse;
		/// <summary>Length of the part relative to the vehicle size (default 1).</summary>
		public float length = 1;
	}

	/// <summary>Repaints one palette swatch: the gradient swatch containing <see cref="from"/> is shaded in <see cref="to"/>.</summary>
	[System.Serializable]
	public class VehicleRecolor
	{
		public string from = "";
		public string to = "";
	}

	[System.Serializable]
	public class VehicleDef
	{
		public string id;
		public string name;
		[JsonConverter(typeof(StringEnumConverter))]
		public TransportMode mode;
		/// <summary>Relative size (1 = car sized).</summary>
		public float size = 1;
		/// <summary>Marks the default vehicle for its transport mode.</summary>
		[JsonProperty("default")]
		public bool isDefault;
		/// <summary>Gap between train cars relative to the part length.</summary>
		public float gap = 0.04f;
		/// <summary>Optional tint applied to all materials (hex).</summary>
		public string tint = "";
		/// <summary>Optional palette repaints, e.g. a white ICE from the blue bullet-train model.</summary>
		public List<VehicleRecolor> recolor = new List<VehicleRecolor>();
		public List<VehiclePart> parts = new List<VehiclePart>();
		public string credit = "";
	}

	class VehicleFile
	{
		public List<VehicleDef> vehicles = new List<VehicleDef>();
	}

	/// <summary>A spawned vehicle: one transform per part (train cars follow the path individually).</summary>
	public class VehicleInstance
	{
		public VehicleDef def;
		public GameObject root;
		public readonly List<Transform> parts = new List<Transform>();
		public readonly List<float> partLengths = new List<float>();

		public void SetActive(bool active)
		{
			if (root != null && root.activeSelf != active) root.SetActive(active);
		}

		public void Destroy()
		{
			if (root != null) Object.Destroy(root);
		}
	}

	/// <summary>
	/// Loads vehicle definitions (vehicles.json) and their OBJ models from StreamingAssets/TravelAnim/Vehicles.
	/// Models are normalized: forward = +Z, up = +Y, length = 1, bottom at y = 0.
	/// </summary>
	public class VehicleLibrary
	{
		public readonly List<VehicleDef> vehicles = new List<VehicleDef>();
		readonly Dictionary<string, (Mesh mesh, Material[] materials)> models = new Dictionary<string, (Mesh, Material[])>();
		readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
		Shader shader;

		public static string Folder => System.IO.Path.Combine(Application.streamingAssetsPath, "TravelAnim", "Vehicles");

		public static VehicleLibrary Load()
		{
			var lib = new VehicleLibrary();
			lib.shader = Resources.Load<Shader>("TravelAnim/Shaders/VehicleLit");
			if (lib.shader == null) lib.shader = Shader.Find("Standard");
			string path = System.IO.Path.Combine(Folder, "vehicles.json");
			if (File.Exists(path))
			{
				try
				{
					var file = JsonConvert.DeserializeObject<VehicleFile>(File.ReadAllText(path));
					if (file?.vehicles != null) lib.vehicles.AddRange(file.vehicles);
				}
				catch (System.Exception e)
				{
					Debug.LogError("TravelAnim: could not read vehicles.json: " + e.Message);
				}
			}
			// Make sure every mode has at least one vehicle
			foreach (TransportMode mode in System.Enum.GetValues(typeof(TransportMode)))
			{
				if (!lib.vehicles.Exists(v => v.mode == mode))
				{
					lib.vehicles.Add(new VehicleDef { id = "fallback-" + mode, name = mode.ToString(), mode = mode, isDefault = true, size = 0.6f, parts = { new VehiclePart { model = "@marker" } } });
				}
			}
			return lib;
		}

		public List<VehicleDef> ForMode(TransportMode mode) => vehicles.FindAll(v => v.mode == mode);

		public VehicleDef Get(string id, TransportMode mode)
		{
			if (!string.IsNullOrEmpty(id))
			{
				var v = vehicles.Find(x => x.id == id);
				if (v != null && v.mode == mode) return v;
			}
			return vehicles.Find(x => x.mode == mode && x.isDefault) ?? vehicles.Find(x => x.mode == mode);
		}

		public VehicleInstance Spawn(VehicleDef def, Transform parent, int layer)
		{
			var inst = new VehicleInstance { def = def };
			inst.root = new GameObject("Vehicle " + def.id);
			inst.root.transform.SetParent(parent, false);
			inst.root.layer = layer;
			Color tint = Color.white;
			if (!string.IsNullOrEmpty(def.tint)) ColorUtility.TryParseHtmlString(def.tint, out tint);

			foreach (var part in def.parts)
			{
				var partRoot = new GameObject("Part " + part.model).transform;
				partRoot.SetParent(inst.root.transform, false);
				partRoot.gameObject.layer = layer;

				var model = new GameObject("Model");
				model.layer = layer;
				model.transform.SetParent(partRoot, false);
				// Centre the model on the part transform (models are normalized to z in [-0.5, 0.5])
				model.transform.localRotation = part.reverse ? Quaternion.Euler(0, 180, 0) : Quaternion.identity;
				model.transform.localScale = Vector3.one * Mathf.Max(0.01f, part.length);

				if (part.model == "@walker" || part.model == "@marker")
				{
					BuildProceduralFigure(model.transform, part.model == "@walker", layer);
				}
				else
				{
					var (mesh, materials) = GetModel(part.model, tint, def.recolor);
					if (mesh != null)
					{
						model.AddComponent<MeshFilter>().sharedMesh = mesh;
						var mr = model.AddComponent<MeshRenderer>();
						mr.sharedMaterials = materials;
						mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
						mr.receiveShadows = true;
					}
					else
					{
						BuildProceduralFigure(model.transform, false, layer);
					}
				}
				inst.parts.Add(partRoot);
				inst.partLengths.Add(Mathf.Max(0.01f, part.length));
			}
			return inst;
		}

		static string RecolorKey(List<VehicleRecolor> rules)
		{
			if (rules == null || rules.Count == 0) return "";
			var sb = new System.Text.StringBuilder();
			foreach (var r in rules) sb.Append(r.from).Append('>').Append(r.to).Append(';');
			return sb.ToString();
		}

		(Mesh, Material[]) GetModel(string name, Color tint, List<VehicleRecolor> recolor)
		{
			string key = name + "|" + ColorUtility.ToHtmlStringRGB(tint) + "|" + RecolorKey(recolor);
			if (models.TryGetValue(key, out var cached)) return cached;

			Mesh mesh = null;
			Material[] mats = new Material[0];
			string objPath = System.IO.Path.Combine(Folder, name + ".obj");
			try
			{
				if (File.Exists(objPath))
				{
					var data = ObjLoader.Parse(File.ReadAllText(objPath));
					mesh = ObjLoader.BuildMesh(data, name);
					string mtlPath = System.IO.Path.Combine(Folder, data.materialLibrary ?? (name + ".mtl"));
					var mtl = File.Exists(mtlPath) ? ObjLoader.ParseMtl(File.ReadAllText(mtlPath)) : new Dictionary<string, ObjMaterial>();
					mats = new Material[data.materialNames.Count];
					for (int i = 0; i < mats.Length; i++)
					{
						mtl.TryGetValue(data.materialNames[i], out var om);
						var m = new Material(shader) { name = name + " " + data.materialNames[i] };
						Color c = om != null ? om.diffuse : new Color(0.8f, 0.8f, 0.82f);
						m.color = c * tint;
						if (om != null && !string.IsNullOrEmpty(om.diffuseTexture))
						{
							var tex = GetTexture(om.diffuseTexture, recolor);
							if (tex != null) m.mainTexture = tex;
						}
						mats[i] = m;
					}
				}
				else
				{
					Debug.LogWarning("TravelAnim: vehicle model not found: " + objPath);
				}
			}
			catch (System.Exception e)
			{
				Debug.LogError($"TravelAnim: failed to load vehicle model '{name}': {e.Message}");
				mesh = null;
			}
			models[key] = (mesh, mats);
			return (mesh, mats);
		}

		Texture2D GetTexture(string file, List<VehicleRecolor> recolor)
		{
			string key = RecolorKey(recolor);
			if (key.Length == 0) return GetTexture(file);
			if (textures.TryGetValue(file + "|" + key, out var painted)) return painted;
			var source = GetTexture(file);
			painted = source != null ? Recolor(source, recolor) : null;
			textures[file + "|" + key] = painted;
			return painted;
		}

		/// <summary>
		/// Floods each swatch from pixels matching "from" (within 3/255) across neighbour steps of
		/// at most 6/255, then shades "to" by the luminance ratio. Mirrors recolour() in Tools/preview/render.py.
		/// </summary>
		static Texture2D Recolor(Texture2D source, List<VehicleRecolor> rules)
		{
			int w = source.width, h = source.height;
			Color32[] src = source.GetPixels32(), dst = (Color32[])src.Clone();
			foreach (var rule in rules)
			{
				if (!ColorUtility.TryParseHtmlString(rule.from, out var fromC) || !ColorUtility.TryParseHtmlString(rule.to, out var toC)) continue;
				Color32 from = fromC, to = toC;
				var mask = new bool[w * h];
				var queue = new Queue<int>();
				for (int i = 0; i < src.Length; i++)
					if (Diff(src[i], from) <= 3) { mask[i] = true; queue.Enqueue(i); }
				while (queue.Count > 0)
				{
					int i = queue.Dequeue(), x = i % w, y = i / w;
					for (int n = 0; n < 4; n++)
					{
						int nx = x + (n == 0 ? 1 : n == 1 ? -1 : 0), ny = y + (n == 2 ? 1 : n == 3 ? -1 : 0);
						if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
						int j = ny * w + nx;
						if (!mask[j] && Diff(src[i], src[j]) <= 6) { mask[j] = true; queue.Enqueue(j); }
					}
				}
				float lumFrom = Mathf.Max(1f, Lum(from));
				for (int i = 0; i < src.Length; i++)
				{
					if (!mask[i]) continue;
					float k = Mathf.Clamp(Lum(src[i]) / lumFrom, 0, 1.4f);
					dst[i] = new Color32((byte)Mathf.Clamp(to.r * k, 0, 255), (byte)Mathf.Clamp(to.g * k, 0, 255),
						(byte)Mathf.Clamp(to.b * k, 0, 255), src[i].a);
				}
			}
			var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = source.name + " recolored", filterMode = source.filterMode, wrapMode = source.wrapMode };
			t.SetPixels32(dst);
			t.Apply(true);
			return t;
		}

		static int Diff(Color32 a, Color32 b) => Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Max(Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b)));
		static float Lum(Color32 c) => .299f * c.r + .587f * c.g + .114f * c.b;

		Texture2D GetTexture(string file)
		{
			if (textures.TryGetValue(file, out var t)) return t;
			string path = System.IO.Path.Combine(Folder, file);
			t = null;
			if (File.Exists(path))
			{
				t = new Texture2D(2, 2, TextureFormat.RGBA32, true);
				t.LoadImage(File.ReadAllBytes(path));
				t.name = file;
				// Colour palette textures: point sampling keeps colours crisp
				t.filterMode = FilterMode.Point;
				t.wrapMode = TextureWrapMode.Repeat;
			}
			textures[file] = t;
			return t;
		}

		Material proceduralMaterial;

		void BuildProceduralFigure(Transform parent, bool walker, int layer)
		{
			if (proceduralMaterial == null)
			{
				proceduralMaterial = new Material(shader) { name = "Figure", color = new Color(0.95f, 0.45f, 0.1f) };
			}
			// A stylized figure (or a simple map pin) built from primitives. Normalized to length ~1.
			if (walker)
			{
				AddPrimitive(PrimitiveType.Capsule, parent, new Vector3(0, 0.55f, 0), new Vector3(0.45f, 0.5f, 0.45f), layer);
				AddPrimitive(PrimitiveType.Sphere, parent, new Vector3(0, 1.3f, 0), Vector3.one * 0.42f, layer);
			}
			else
			{
				AddPrimitive(PrimitiveType.Sphere, parent, new Vector3(0, 0.5f, 0), Vector3.one * 0.8f, layer);
			}
		}

		void AddPrimitive(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, int layer)
		{
			var go = GameObject.CreatePrimitive(type);
			var col = go.GetComponent<Collider>();
			if (col != null) Object.Destroy(col);
			go.layer = layer;
			go.transform.SetParent(parent, false);
			go.transform.localPosition = pos;
			go.transform.localScale = scale;
			go.GetComponent<MeshRenderer>().sharedMaterial = proceduralMaterial;
		}
	}
}
