using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace TravelAnim
{
	// Close-up detail from Sentinel-2 cloudless 2016 imagery (EOxCloudless, CC BY 4.0).
	// The globe's own colour maps are about 1.2 km per pixel; this adds up to
	// about 10 m per pixel near the camera. The `s2cloudless` WMTS layer uses the
	// WGS84 grid: level z has 2^(z+1) x 2^z tiles of 256 px from 90N / 180W.
	// Tiles are downloaded once into a cache folder, so later renders run offline.
	// Export builds each frame's mosaic before rendering (deterministic, R11);
	// the preview builds it in the background and keeps the old one meanwhile.
	// The terrain shader blends _TA_DetailTex inside _TA_DetailRect.
	sealed class SatelliteImagery : IDisposable
	{
		public const string Credit = "Imagery: EOxCloudless 2016 by EOX IT Services GmbH, contains modified Copernicus Sentinel data 2016, CC BY 4.0";
		const string Url = "https://tiles.maps.eox.at/wmts/1.0.0/s2cloudless/default/WGS84/{0}/{1}/{2}.jpg";
		const int Tile = 256;
		const int MaxLevel = 13;
		// The game's colour maps have 32768 px around the globe: imagery level 6.
		const float BaseLevel = 6;

		static readonly int DetailTex = Shader.PropertyToID("_TA_DetailTex");
		static readonly int DetailRect = Shader.PropertyToID("_TA_DetailRect");
		static readonly int DetailWeight = Shader.PropertyToID("_TA_DetailWeight");

		readonly string folder;
		readonly bool online;
		Texture2D mosaic;
		Box current;
		Task<Dictionary<(int, int, int), byte[]>> pending;
		Box pendingBox;

		public bool Active { get; private set; }

		struct Box
		{
			public int z, row0, row1, col0, col1;
			public bool Valid => z > 0;
			public double Degrees => 180.0 / (1 << z);
			public bool Contains(Box b) => Valid && b.z == z && b.row0 >= row0 && b.row1 <= row1 && b.col0 >= col0 && b.col1 <= col1;
			public int Count => (row1 - row0 + 1) * (col1 - col0 + 1);
		}

		public static string DefaultFolder =>
			System.IO.Path.Combine(Application.persistentDataPath, "TileCache", "s2cloudless");

		public SatelliteImagery(string folder, bool online = true)
		{
			this.folder = folder;
			this.online = online;
			Shader.SetGlobalFloat(DetailWeight, 0);
			// Sentinel-2 is a little paler than the globe's colour maps (untuned).
			Shader.SetGlobalVector(Shader.PropertyToID("_TA_DetailGrade"), new Vector4(1.1f, 1.05f, 0, 0));
		}

		public void Disable()
		{
			Active = false;
			Shader.SetGlobalFloat(DetailWeight, 0);
		}

		// Chooses the imagery level from the camera and the output height, so the
		// level (and so every pixel) depends on the frame time only.
		public void Update(Camera camera, float worldRadius, int outputHeight, int maxTexture, bool blocking)
		{
			Active = false;
			Shader.SetGlobalFloat(DetailWeight, 0);
			if (!Request(camera, worldRadius, outputHeight, maxTexture, out var want, out float weight)) return;
			if (!current.Contains(want))
			{
				var grown = Grow(want, maxTexture);
				if (blocking)
				{
					pending = null;
					Install(grown, Fetch(grown, CancellationToken.None));
				}
				else
				{
					if (pending != null && pending.IsCompleted)
					{
						var result = pending;
						pending = null;
						if (result.Status == TaskStatus.RanToCompletion) Install(pendingBox, result.Result);
					}
					if (!current.Contains(want) && (pending == null || !pendingBox.Contains(want)))
					{
						pendingBox = grown;
						pending = Task.Run(() => Fetch(grown, CancellationToken.None));
					}
				}
			}
			// While a new mosaic loads, the preview keeps showing the old one where it overlaps.
			if (!mosaic) return;
			double d = current.Degrees;
			Shader.SetGlobalTexture(DetailTex, mosaic);
			// x = west longitude, y = south latitude, z/w = span in degrees.
			Shader.SetGlobalVector(DetailRect, new Vector4((float)(current.col0 * d - 180), (float)(90 - (current.row1 + 1) * d),
				(float)((current.col1 - current.col0 + 1) * d), (float)((current.row1 - current.row0 + 1) * d)));
			Shader.SetGlobalFloat(DetailWeight, weight);
			Active = true;
		}

		bool Request(Camera camera, float radius, int outputHeight, int maxTexture, out Box box, out float weight)
		{
			box = default;
			weight = 0;
			Vector3 eye = camera.transform.position;
			if (!Hit(eye, camera.transform.forward, radius, out Vector3 focus)) return false;
			float pixel = 2 * Mathf.Tan(camera.fieldOfView * .5f * Mathf.Deg2Rad) / outputHeight;
			double degrees = Vector3.Distance(eye, focus) * pixel / radius * Mathf.Rad2Deg;
			double need = Math.Log(180 / (Tile * degrees), 2);
			weight = Mathf.Clamp01((float)(need - BaseLevel - .4));
			if (weight <= 0) return false;
			int z = (int)Math.Min(MaxLevel, Math.Max(BaseLevel + 1, Math.Ceiling(need - .25)));

			var focusGeo = GeoUtil.ToGeo(focus);
			double lat0 = focusGeo.lat, lat1 = focusGeo.lat, lon0 = focusGeo.lon, lon1 = focusGeo.lon;
			for (int y = 0; y <= 8; y++)
			for (int x = 0; x <= 8; x++)
			{
				var ray = camera.ViewportPointToRay(new Vector3(x / 8f, y / 8f, 0));
				if (!Hit(ray.origin, ray.direction, radius, out Vector3 point)) continue;
				var g = GeoUtil.ToGeo(point);
				double lon = focusGeo.lon + GeoUtil.WrapAngle((float)(g.lon - focusGeo.lon));
				lat0 = Math.Min(lat0, g.lat); lat1 = Math.Max(lat1, g.lat);
				lon0 = Math.Min(lon0, lon); lon1 = Math.Max(lon1, lon);
			}
			for (; ; z--)
			{
				box = Cover(z, lat0, lat1, lon0, lon1);
				if (z <= BaseLevel + 1 || Fits(Grow(box, int.MaxValue), maxTexture)) break;
			}
			return true;
		}

		static bool Hit(Vector3 origin, Vector3 direction, float radius, out Vector3 point)
		{
			point = default;
			float b = Vector3.Dot(origin, direction);
			float det = b * b - (origin.sqrMagnitude - radius * radius);
			if (det < 0) return false;
			float t = -b - Mathf.Sqrt(det);
			if (t < 0) return false;
			point = origin + direction * t;
			return true;
		}

		static Box Cover(int z, double lat0, double lat1, double lon0, double lon1)
		{
			double d = 180.0 / (1 << z);
			return new Box
			{
				z = z,
				row0 = Math.Max(0, (int)Math.Floor((90 - lat1) / d)),
				row1 = Math.Min((1 << z) - 1, (int)Math.Floor((90 - lat0) / d)),
				col0 = (int)Math.Floor((lon0 + 180) / d),
				col1 = (int)Math.Floor((lon1 + 180) / d),
			};
		}

		static bool Fits(Box b, int maxTexture) =>
			(b.col1 - b.col0 + 1) * Tile <= maxTexture && (b.row1 - b.row0 + 1) * Tile <= maxTexture;

		// A margin of tiles around the view, so the mosaic is rebuilt rarely.
		static Box Grow(Box b, int maxTexture)
		{
			int limit = Math.Max(1, maxTexture / Tile);
			int w = b.col1 - b.col0 + 1, h = b.row1 - b.row0 + 1;
			int mx = Math.Max(0, Math.Min(Math.Max(1, w / 3), (limit - w) / 2));
			int my = Math.Max(0, Math.Min(Math.Max(1, h / 3), (limit - h) / 2));
			b.col0 -= mx; b.col1 += mx;
			b.row0 = Math.Max(0, b.row0 - my);
			b.row1 = Math.Min((1 << b.z) - 1, b.row1 + my);
			return b;
		}

		string PathOf(int z, int row, int col) =>
			System.IO.Path.Combine(folder, z.ToString(), row.ToString(), col + ".jpg");

		// Runs off the main thread in the preview: file and network IO only.
		Dictionary<(int, int, int), byte[]> Fetch(Box box, CancellationToken cancel)
		{
			var tiles = new Dictionary<(int, int, int), byte[]>();
			int columns = 1 << (box.z + 1);
			for (int r = box.row0; r <= box.row1; r++)
			for (int c = box.col0; c <= box.col1; c++)
			{
				cancel.ThrowIfCancellationRequested();
				int col = ((c % columns) + columns) % columns;
				string file = PathOf(box.z, r, col);
				byte[] data = null;
				if (File.Exists(file)) data = File.ReadAllBytes(file);
				else if (online) data = Download(box.z, r, col, file);
				tiles[(box.z, r, c)] = data;
			}
			return tiles;
		}

		byte[] Download(int z, int row, int col, string file)
		{
			for (int attempt = 0; attempt < 4; attempt++)
			{
				try
				{
					var request = (HttpWebRequest)WebRequest.Create(string.Format(Url, z, row, col));
					request.UserAgent = "TravelAnim/1 (tile cache)";
					request.Timeout = request.ReadWriteTimeout = 30000;
					using (var response = (HttpWebResponse)request.GetResponse())
					using (var stream = response.GetResponseStream())
					using (var memory = new MemoryStream())
					{
						stream.CopyTo(memory);
						byte[] data = memory.ToArray();
						Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
						string part = file + ".part" + Thread.CurrentThread.ManagedThreadId;
						File.WriteAllBytes(part, data);
						if (File.Exists(file)) File.Delete(part);
						else File.Move(part, file);
						return data;
					}
				}
				catch (WebException e) when (e.Response is HttpWebResponse r && r.StatusCode == HttpStatusCode.NotFound)
				{
					return null;
				}
				catch (Exception e) when (e is WebException || e is IOException)
				{
					Thread.Sleep(1000 << attempt);
				}
			}
			return null;
		}

		// Main thread: decode the tiles and upload one mipmapped texture.
		void Install(Box box, Dictionary<(int, int, int), byte[]> tiles)
		{
			int w = (box.col1 - box.col0 + 1) * Tile, h = (box.row1 - box.row0 + 1) * Tile;
			if (!mosaic || mosaic.width != w || mosaic.height != h)
			{
				if (mosaic) UnityEngine.Object.Destroy(mosaic);
				mosaic = new Texture2D(w, h, TextureFormat.RGBA32, true)
				{
					name = "Satellite imagery",
					wrapMode = TextureWrapMode.Clamp,
					filterMode = FilterMode.Trilinear,
					anisoLevel = 8,
				};
			}
			var pixels = new Color32[w * h];
			var decoder = new Texture2D(2, 2, TextureFormat.RGB24, false);
			var missing = new Color32(0, 0, 0, 0); // alpha 0: the shader keeps the globe
			try
			{
				foreach (var pair in tiles)
				{
					int r = pair.Key.Item2 - box.row0, c = pair.Key.Item3 - box.col0;
					Color32[] source = null;
					if (pair.Value != null && decoder.LoadImage(pair.Value) && decoder.width == Tile && decoder.height == Tile)
						source = decoder.GetPixels32();
					// Texture rows run bottom-up; mosaic row 0 is the northern edge.
					int y0 = h - (r + 1) * Tile;
					for (int y = 0; y < Tile; y++)
					{
						int to = (y0 + y) * w + c * Tile;
						if (source != null) Array.Copy(source, y * Tile, pixels, to, Tile);
						else for (int x = 0; x < Tile; x++) pixels[to + x] = missing;
					}
				}
			}
			finally { UnityEngine.Object.Destroy(decoder); }
			mosaic.SetPixels32(pixels);
			mosaic.Apply(true);
			current = box;
		}

		public void Dispose()
		{
			Shader.SetGlobalFloat(DetailWeight, 0);
			if (mosaic) UnityEngine.Object.Destroy(mosaic);
		}
	}
}
