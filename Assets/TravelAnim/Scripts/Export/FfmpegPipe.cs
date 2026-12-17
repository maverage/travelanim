using System;
using System.Diagnostics;
using System.IO;

namespace TravelAnim
{
	sealed class FfmpegPipe : IDisposable
	{
		readonly Process process;
		readonly Stream input;
		string error;

		public static string Find(string bundledFolder)
		{
			string exe = System.IO.Path.DirectorySeparatorChar == '\\' ? "ffmpeg.exe" : "ffmpeg";
			string configured = Environment.GetEnvironmentVariable("TRAVELANIM_FFMPEG");
			if (!string.IsNullOrWhiteSpace(configured))
			{
				if (!File.Exists(configured)) throw new FileNotFoundException("Check TRAVELANIM_FFMPEG", configured);
				return System.IO.Path.GetFullPath(configured);
			}
			var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator);
			string In(string dir)
			{
				if (string.IsNullOrWhiteSpace(dir) || !System.IO.Path.IsPathRooted(dir)) return null;
				string file = System.IO.Path.Combine(dir, exe);
				return File.Exists(file) ? file : null;
			}
			if (In(bundledFolder) is string bundled) return bundled;
			foreach (string dir in dirs)
				if (In(dir) is string path) return path;
			return In("/usr/local/bin") ?? In("/opt/homebrew/bin");
		}

		static string Quote(string file)
		{
			if (file.Contains("\"")) throw new ArgumentException("Unexpected quote in file name.");
			return "\"" + System.IO.Path.GetFullPath(file) + "\"";
		}

		public FfmpegPipe(string exe, string output, VideoFormat format, int width, int height,
			int fps, int frames, int quality, string audio)
		{
			bool prores = format == VideoFormat.MOV_ProRes;
			string codec = format == VideoFormat.MP4_H265 ? "libx265" : "libx264";
			string args = $"-hide_banner -loglevel error -n -f rawvideo -pix_fmt rgba -s {width}x{height} -framerate {fps} -i pipe:0 ";
			if (!string.IsNullOrWhiteSpace(audio))
			{
				if (!File.Exists(audio)) throw new FileNotFoundException("Audio file missing.", audio);
				args += "-i " + Quote(audio) + " -map 0:v:0 -map 1:a:0 -af apad -c:a " +
					(prores ? "pcm_s16le " : "aac -b:a 192k ");
			}
			args += "-t " + (frames / (double)fps).ToString("F9", System.Globalization.CultureInfo.InvariantCulture);
			args += " -vf vflip " + (prores ? "-c:v prores_ks -profile:v 3 -pix_fmt yuv422p10le " :
				$"-c:v {codec} -crf {Math.Min(51, Math.Max(0, quality))} -pix_fmt yuv420p -movflags +faststart ");
			process = new Process { StartInfo = new ProcessStartInfo(exe, args + Quote(output))
			{
				UseShellExecute = false, CreateNoWindow = true,
				RedirectStandardInput = true, RedirectStandardError = true
			}};
			process.ErrorDataReceived += (_, line) => { if (!string.IsNullOrEmpty(line.Data)) error = line.Data; };
			process.Start();
			process.BeginErrorReadLine();
			input = process.StandardInput.BaseStream;
		}

		public void Write(byte[] bytes)
		{
			try { input.Write(bytes, 0, bytes.Length); }
			catch (IOException e) { throw new IOException(error ?? "FFmpeg pipe closed.", e); }
		}

		public void Finish()
		{
			input.Close();
			process.WaitForExit();
			if (process.ExitCode != 0) throw new IOException(error ?? "FFmpeg failed (" + process.ExitCode + ")");
		}

		public void Dispose()
		{
			try { if (!process.HasExited) process.Kill(); }
			finally { input.Dispose(); process.Dispose(); }
		}
	}
}
