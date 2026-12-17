using System;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace TravelAnim
{
	public static class PlayerBuild
	{
		public static void BuildLinux()
		{
			string[] args = Environment.GetCommandLineArgs();
			int index = Array.IndexOf(args, "-expectedVersion");
			if (index < 0 || index + 1 >= args.Length || args[index + 1] != Application.unityVersion)
				throw new InvalidOperationException("Use the Unity version from ProjectSettings/ProjectVersion.txt.");

			var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
			{
				scenes = new[] { "Assets/Scenes/Game.unity" },
				target = BuildTarget.StandaloneLinux64,
				locationPathName = "/output/TravelAnim.x86_64",
				options = BuildOptions.StrictMode
			});
			if (report.summary.result != BuildResult.Succeeded)
				throw new InvalidOperationException("TravelAnim build failed: " + report.summary.result);
		}
	}
}
