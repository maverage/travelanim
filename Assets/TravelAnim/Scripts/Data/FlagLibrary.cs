using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace TravelAnim
{
	/// <summary>Loads country flag images (StreamingAssets/TravelAnim/Flags/{iso2}.png) on demand.</summary>
	public static class FlagLibrary
	{
		static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

		public static string Folder => System.IO.Path.Combine(Application.streamingAssetsPath, "TravelAnim", "Flags");

		public static Texture2D Get(string countryCode)
		{
			if (string.IsNullOrEmpty(countryCode)) return null;
			string key = countryCode.Trim().ToLowerInvariant();
			if (cache.TryGetValue(key, out var tex)) return tex;

			tex = null;
			string path = System.IO.Path.Combine(Folder, key + ".png");
			if (File.Exists(path))
			{
				tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
				if (tex.LoadImage(File.ReadAllBytes(path)))
				{
					tex.name = "Flag " + key;
					tex.wrapMode = TextureWrapMode.Clamp;
					tex.filterMode = FilterMode.Trilinear;
					tex.anisoLevel = 4;
				}
				else
				{
					Object.Destroy(tex);
					tex = null;
				}
			}
			cache[key] = tex;
			return tex;
		}
	}
}
