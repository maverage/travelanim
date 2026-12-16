using UnityEngine;
using UnityEngine.Rendering;

namespace TravelAnim
{
	/// <summary>
	/// CPU copies of the game's terrain height map and land mask, used to place vehicles and route lines
	/// on top of the terrain and to route ships around land.
	/// </summary>
	public class WorldData
	{
		public readonly float worldRadius;
		public readonly float heightMultiplier;

		byte[] heights;
		int heightW, heightH;
		byte[] land;
		int landW, landH;

		public bool HasHeights => heights != null;
		public bool HasLandMask => land != null;

		public WorldData(float worldRadius, float heightMultiplier)
		{
			this.worldRadius = worldRadius;
			this.heightMultiplier = heightMultiplier;
		}

		/// <summary>Reads back the height lookup and country index textures from the GPU (blocking, done once at startup).</summary>
		public static WorldData Create(WorldLookup lookup)
		{
			float radius = 150;
			float mult = 3.5f;
			if (lookup != null && lookup.heightSettings != null)
			{
				radius = lookup.heightSettings.worldRadius;
				mult = lookup.heightSettings.heightMultiplier;
			}
			var data = new WorldData(radius, mult);
			if (lookup == null)
			{
				Debug.LogWarning("TravelAnim: WorldLookup not found, terrain heights unavailable.");
				return data;
			}

			try
			{
				RenderTexture heightTex = lookup.HeightLookupTexture;
				if (heightTex != null)
				{
					data.heights = ReadSingleChannel(heightTex, 2048, 1024, out data.heightW, out data.heightH);
				}
			}
			catch (System.Exception e)
			{
				Debug.LogWarning("TravelAnim: could not read terrain heights: " + e.Message);
			}

			try
			{
				if (lookup.countryIndices != null)
				{
					data.land = ReadSingleChannel(lookup.countryIndices, 2880, 1440, out data.landW, out data.landH);
					// Convert country index channel into a land mask (index 0 = ocean)
					for (int i = 0; i < data.land.Length; i++)
					{
						data.land[i] = (byte)(data.land[i] > 0 ? 1 : 0);
					}
				}
			}
			catch (System.Exception e)
			{
				Debug.LogWarning("TravelAnim: could not read land mask: " + e.Message);
			}

			data.FixOrientation();
			return data;
		}

		static byte[] ReadSingleChannel(Texture source, int width, int height, out int w, out int h)
		{
			w = width;
			h = height;
			bool r8 = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8);
			var format = r8 ? RenderTextureFormat.R8 : RenderTextureFormat.ARGB32;
			var rt = RenderTexture.GetTemporary(width, height, 0, format, RenderTextureReadWrite.Linear);
			var oldFilter = source.filterMode;
			source.filterMode = FilterMode.Point;
			Graphics.Blit(source, rt);
			source.filterMode = oldFilter;

			byte[] result = new byte[width * height];
			if (SystemInfo.supportsAsyncGPUReadback)
			{
				var request = AsyncGPUReadback.Request(rt, 0, r8 ? TextureFormat.R8 : TextureFormat.RGBA32);
				request.WaitForCompletion();
				if (request.hasError) throw new System.Exception("GPU readback failed");
				var raw = request.GetData<byte>();
				int stride = r8 ? 1 : 4;
				for (int i = 0; i < result.Length; i++)
				{
					result[i] = raw[i * stride];
				}
			}
			else
			{
				var prev = RenderTexture.active;
				RenderTexture.active = rt;
				var tex = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
				tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
				tex.Apply();
				RenderTexture.active = prev;
				var pixels = tex.GetPixels32();
				for (int i = 0; i < result.Length; i++)
				{
					result[i] = pixels[i].r;
				}
				Object.Destroy(tex);
			}
			RenderTexture.ReleaseTemporary(rt);
			return result;
		}

		// Row 0 of the readback should be the southern edge (v = 0). Verify with Antarctica (land) vs the Arctic Ocean (water)
		// and flip if necessary, so the code works regardless of graphics API conventions.
		void FixOrientation()
		{
			if (land != null)
			{
				int southRow = Mathf.RoundToInt(landH * 0.03f);
				int northRow = landH - 1 - Mathf.RoundToInt(landH * 0.03f);
				float south = RowAverage(land, landW, southRow);
				float north = RowAverage(land, landW, northRow);
				if (north > south)
				{
					Flip(land, landW, landH);
					if (heights != null) Flip(heights, heightW, heightH);
					Debug.Log("TravelAnim: world data readback was upside down, flipped.");
				}
			}
		}

		static float RowAverage(byte[] data, int w, int row)
		{
			float sum = 0;
			for (int x = 0; x < w; x++) sum += data[row * w + x];
			return sum / w;
		}

		static void Flip(byte[] data, int w, int h)
		{
			var tmp = new byte[w];
			for (int y = 0; y < h / 2; y++)
			{
				int a = y * w;
				int b = (h - 1 - y) * w;
				System.Array.Copy(data, a, tmp, 0, w);
				System.Array.Copy(data, b, data, a, w);
				System.Array.Copy(tmp, 0, data, b, w);
			}
		}

		static void DirToUV(Vector3 dir, out float u, out float v)
		{
			dir.Normalize();
			float lat = Mathf.Asin(Mathf.Clamp(dir.y, -1, 1));
			float lon = Mathf.Atan2(dir.x, -dir.z);
			u = (lon + Mathf.PI) / (2 * Mathf.PI);
			v = (lat + Mathf.PI / 2) / Mathf.PI;
		}

		/// <summary>Normalized terrain height [0,1] (bilinear).</summary>
		public float HeightT(Vector3 dir)
		{
			if (heights == null) return 0;
			DirToUV(dir, out float u, out float v);
			float x = u * heightW - 0.5f;
			float y = v * heightH - 0.5f;
			int x0 = Mathf.FloorToInt(x);
			int y0 = Mathf.FloorToInt(y);
			float fx = x - x0;
			float fy = y - y0;
			float h00 = H(x0, y0), h10 = H(x0 + 1, y0), h01 = H(x0, y0 + 1), h11 = H(x0 + 1, y0 + 1);
			return Mathf.Lerp(Mathf.Lerp(h00, h10, fx), Mathf.Lerp(h01, h11, fx), fy) / 255f;
		}

		float H(int x, int y)
		{
			x = ((x % heightW) + heightW) % heightW;
			y = Mathf.Clamp(y, 0, heightH - 1);
			return heights[y * heightW + x];
		}

		/// <summary>Radius of the visible surface (terrain or sea level) in world units.</summary>
		public float SurfaceRadius(Vector3 dir)
		{
			return worldRadius + Mathf.Max(0, HeightT(dir)) * heightMultiplier;
		}

		public bool IsLand(Vector3 dir)
		{
			if (land == null) return false;
			DirToUV(dir, out float u, out float v);
			return IsLandUV(u, v);
		}

		public bool IsLandUV(float u, float v)
		{
			if (land == null) return false;
			int x = Mathf.Clamp((int)(u * landW), 0, landW - 1);
			int y = Mathf.Clamp((int)(v * landH), 0, landH - 1);
			return land[y * landW + x] != 0;
		}

		/// <summary>True if any land is found in a small neighbourhood (used to keep ships slightly off the coast).</summary>
		public bool IsLandNear(float u, float v, int radiusPixels)
		{
			if (land == null) return false;
			int cx = (int)(u * landW);
			int cy = (int)(v * landH);
			for (int dy = -radiusPixels; dy <= radiusPixels; dy++)
			{
				int y = cy + dy;
				if (y < 0 || y >= landH) continue;
				for (int dx = -radiusPixels; dx <= radiusPixels; dx++)
				{
					int x = ((cx + dx) % landW + landW) % landW;
					if (land[y * landW + x] != 0) return true;
				}
			}
			return false;
		}
	}
}
