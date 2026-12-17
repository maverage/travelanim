using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace TravelAnim
{
	// A single pending readback bounds GPU memory and preserves frame order.
	sealed class VideoExporter : IDisposable
	{
		public readonly int count, fps;
		public readonly string destination;
		public readonly bool fallback;
		public int Frame { get; private set; }
		public float TimeSeconds => Frame / (float)fps;
		readonly FfmpegPipe pipe;
		readonly Texture2D pixels;
		readonly byte[] buffer;
		AsyncGPUReadbackRequest pending;
		bool waiting;

		public VideoExporter(RoutePlan plan, string folder)
		{
			if (plan.IsEmpty) throw new InvalidOperationException("Add a stop first.");
			var settings = plan.project.export;
			fps = settings.fps;
			count = Mathf.Max(1, Mathf.CeilToInt(plan.Duration * fps));
			var size = settings.GetSize();
			string name = string.IsNullOrWhiteSpace(settings.fileName) ? plan.project.title : settings.fileName;
			foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
			name = name.Trim().Trim('.');
			if (name.Length == 0) name = "Journey";
			Directory.CreateDirectory(folder);
			bool png = settings.format == VideoFormat.PNG_Sequence;
			string exe = png ? null : FfmpegPipe.Find(System.IO.Path.Combine(Application.streamingAssetsPath, "TravelAnim"));
			fallback = !png && exe == null;
			string extension = exe == null ? "" : settings.format == VideoFormat.MOV_ProRes ? ".mov" : ".mp4";
			string prefix = System.IO.Path.Combine(folder, name);
			destination = prefix + extension;
			for (int i = 2; File.Exists(destination) || Directory.Exists(destination); i++)
				destination = prefix + "-" + i + extension;
			if (exe == null) Directory.CreateDirectory(destination);
			else
			{
				buffer = new byte[size.x * size.y * 4];
				pipe = new FfmpegPipe(exe, destination, settings.format, size.x, size.y, fps, count, settings.quality, settings.audioFile);
			}
			if (pipe == null || !SystemInfo.supportsAsyncGPUReadback)
				pixels = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false);
		}

		public bool Waiting => waiting;

		public bool Capture(RenderTexture image)
		{
			if (pixels != null)
			{
				var old = RenderTexture.active;
				try
				{
					RenderTexture.active = image;
					pixels.ReadPixels(new Rect(0, 0, image.width, image.height), 0, 0, false);
				}
				finally { RenderTexture.active = old; }
				if (pipe == null)
					File.WriteAllBytes(System.IO.Path.Combine(destination, $"frame-{Frame:D06}.png"), pixels.EncodeToPNG());
				else pipe.Write(pixels.GetRawTextureData());
			}
			else
			{
				if (!waiting)
				{
					pending = AsyncGPUReadback.Request(image, 0, TextureFormat.RGBA32);
					waiting = true;
					return false;
				}
				if (!pending.done) return false;
				waiting = false;
				if (pending.hasError) throw new IOException("GPU readback failed.");
				pending.GetData<byte>().CopyTo(buffer);
				pipe.Write(buffer);
			}
			if (++Frame < count) return false;
			pipe?.Finish();
			return true;
		}

		public void Dispose()
		{
			if (waiting) pending.WaitForCompletion();
			if (pixels) UnityEngine.Object.Destroy(pixels);
			pipe?.Dispose();
		}
	}
}
