using System;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TravelAnim
{
	[DefaultExecutionOrder(-50)]
	public sealed partial class TravelAnimApp : MonoBehaviour
	{
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		static void Bootstrap()
		{
			if (SceneManager.GetActiveScene().name == "Game" && !FindObjectOfType<TravelAnimApp>())
				new GameObject("TravelAnim Studio").AddComponent<TravelAnimApp>();
		}

		LoadingManager loader;
		WorldData world;
		SeaRouter sea;
		VehicleLibrary library;
		PlaceDatabase places;
		TravelProject project;
		RoutePlan plan;
		CameraDirector director;
		OutputTarget target;
		LabelOverlay labels;
		RouteLineRenderer lines;
		VehicleRig vehicles;
		VideoExporter export;
		SatelliteImagery imagery;
		readonly FrameState frame = new FrameState();
		bool batch, playing, dirty, failed;
		float time;
		string message = "";
		string projectFile;
		static string Sample => System.IO.Path.Combine(Application.streamingAssetsPath, "TravelAnim", "Samples", "Asia.travel.json");

		void Start()
		{
			try
			{
				string[] args = Environment.GetCommandLineArgs();
				int index = Array.IndexOf(args, "--render");
				batch = index >= 0;
				if (batch && index + 1 >= args.Length) throw new ArgumentException("Expected --render <project.travel.json>");
				loader = FindObjectOfType<LoadingManager>();
				if (!loader || !Camera.main) throw new InvalidOperationException("Missing globe loader or main camera.");
				var solar = FindObjectOfType<SolarSystem.SolarSystemManager>();
				if (solar)
				{
					solar.animate = false;
					solar.sun.animateSunColour = false;
					solar.enabled = false;
					solar.earth.UpdateOrbit(solar.yearT, solar.dayT, solar.geocentric);
					solar.stars.UpdateFixedStars(solar.earth, solar.geocentric);
				}
				foreach (var lod in FindObjectsOfType<SimpleLodSystem>()) lod.numFramesPerUpdate = 1;
				world = WorldData.Create(loader.worldLookup);
				library = VehicleLibrary.Load();
				target = new OutputTarget(Camera.main, transform);
				labels = new LabelOverlay(target.overlay, transform);
				lines = new RouteLineRenderer(transform);
				vehicles = new VehicleRig(library, transform);
				int cache = Array.IndexOf(args, "--tile-cache");
				imagery = new SatelliteImagery(cache >= 0 && cache + 1 < args.Length ? args[cache + 1] : SatelliteImagery.DefaultFolder,
					Array.IndexOf(args, "--offline") < 0);
				projectFile = System.IO.Path.Combine(Application.persistentDataPath, "Journey.travel.json");
				LoadProject(batch ? args[index + 1] : Sample);
				if (batch)
				{
					int output = Array.IndexOf(args, "--output");
					if (output >= 0) project.export.outputFolder = args[output + 1];
					BeginExport();
				}
				else
				{
					places = PlaceDatabase.Load(PlaceDatabase.DefaultFolder);
					playing = true;
				}
			}
			catch (Exception e) { Fail(e); }
		}

		void LoadProject(string path)
		{
			var next = TravelProject.FromJson(File.ReadAllText(path));
			Rebuild(next);
			time = 0;
			message = "Opened " + path;
		}

		void Rebuild(TravelProject next)
		{
			next.Validate();
			if (sea == null && world.HasLandMask && next.legs.Exists(l => l.mode == TransportMode.Ship || l.pathSource == PathSource.Sea))
				sea = new SeaRouter(world);
			var nextPlan = new RoutePlan(next, world, sea, library);
			target.Resize(next.export.GetSize());
			director = new CameraDirector(nextPlan, target.globe.aspect);
			labels.Build(nextPlan);
			loader.countryOutlineLoader.gameObject.SetActive(next.style.showCountryBorders);
			project = next;
			plan = nextPlan;
			time = Mathf.Min(time, plan.Duration);
			dirty = false;
		}

		void BeginExport()
		{
			if (dirty) Rebuild(project);
			string folder = project.export.outputFolder;
			if (string.IsNullOrWhiteSpace(folder)) folder = System.IO.Path.Combine(Application.persistentDataPath, "Exports");
			export = new VideoExporter(plan, folder);
			playing = false;
			message = (export.fallback ? "FFmpeg missing, writing PNGs to " : "Writing ") + export.destination;
			Debug.Log(message);
			foreach (string warning in plan.warnings) Debug.LogWarning(warning);
		}

		void EndExport()
		{
			var old = export;
			export = null;
			old?.Dispose();
		}

		// Supply this frame's sun direction before CityLights.Update submits its draws.
		void Update()
		{
			if (failed) return;
			try
			{
				if (dirty) Rebuild(project);
				if (export == null && playing)
				{
					time = Mathf.Min(time + Time.unscaledDeltaTime, plan.Duration);
					if (time >= plan.Duration) playing = false;
				}
				if (export == null || !export.Waiting)
				{
					plan.Evaluate(export?.TimeSeconds ?? time, frame);
					director.Apply(target.globe, frame, loader.sunLight);
				}
			}
			catch (Exception e) { Fail(e); }
		}

		void LateUpdate()
		{
			if (failed) return;
			try
			{
				if (export == null || !export.Waiting)
				{
					lines.Draw(target.globe, plan, frame);
					vehicles.Draw(target.globe, plan, frame);
					var image = target.Image;
					if (project.style.satelliteImagery)
						imagery.Update(target.globe, plan.worldRadius, image.height,
							Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.Max(image.width, image.height) * 2), 2048,
								Mathf.Min(8192, SystemInfo.maxTextureSize)), blocking: export != null);
					else imagery.Disable();
					labels.Draw(target.globe, plan, frame);
					labels.ShowCredit(imagery.Active ? SatelliteImagery.Credit : null);
					target.Render();
				}
				if (export != null && export.Capture(target.Image))
				{
					message = "Saved " + export.destination;
					EndExport();
					Debug.Log(message);
					if (batch) Application.Quit(0);
				}
			}
			catch (Exception e)
			{
				if (batch || export == null) Fail(e);
				else { EndExport(); Report(e); }
			}
		}

		void Report(Exception e)
		{
			message = e.Message;
			Debug.LogException(e);
		}

		void Fail(Exception e)
		{
			failed = true;
			Report(e);
			EndExport();
			if (batch) Application.Quit(1);
		}

		void OnDestroy()
		{
			EndExport();
			imagery?.Dispose();
			labels?.Dispose();
			lines?.Dispose();
			target?.Dispose();
		}
	}
}
