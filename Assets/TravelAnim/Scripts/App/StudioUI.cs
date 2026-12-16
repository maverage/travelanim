using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace TravelAnim
{
	public sealed partial class TravelAnimApp
	{
		int tab;
		Vector2 scroll;
		string query = "", trackFile = "";
		List<PlaceResult> results = new List<PlaceResult>();
		TransportMode addMode;
		bool fetching;
		static readonly string[] Modes = Enum.GetNames(typeof(TransportMode));
		static readonly string[] Cameras = Enum.GetNames(typeof(CameraMode));
		static readonly string[] Formats = Enum.GetNames(typeof(VideoFormat));

		void OnGUI()
		{
			if (batch) return;
			if (failed || plan == null)
			{
				GUI.Label(new Rect(20, 20, Screen.width - 40, 100), message);
				return;
			}
			float width = Mathf.Min(390, Screen.width * .46f);
			GUI.DrawTexture(new Rect(width + 12, 12, Screen.width - width - 24, Mathf.Max(1, Screen.height - 90)),
				target.Image, ScaleMode.ScaleToFit);
			GUILayout.BeginArea(new Rect(width + 12, Screen.height - 64, Screen.width - width - 24, 60));
			if (export != null)
			{
				GUILayout.Label($"Rendering frame {export.Frame + 1} of {export.count}");
				if (GUILayout.Button("Cancel export"))
				{
					EndExport();
					message = "Cancelled. Partial output may remain.";
				}
			}
			else
			{
				GUILayout.BeginHorizontal();
				if (GUILayout.Button(playing ? "Pause" : "Play", GUILayout.Width(72)))
				{
					if (time >= plan.Duration) time = 0;
					playing = !playing;
				}
				GUILayout.Label($"{time:0.00} / {plan.Duration:0.00} s");
				GUILayout.EndHorizontal();
				float seek = GUILayout.HorizontalSlider(time, 0, Mathf.Max(.01f, plan.Duration));
				if (seek != time) { playing = false; time = seek; }
			}
			GUILayout.EndArea();

			GUILayout.BeginArea(new Rect(6, 6, width - 8, Screen.height - 12), GUI.skin.box);
			GUILayout.Label("TRAVELANIM   /   STUDIO");
			GUI.enabled = export == null && !fetching;
			project.title = GUILayout.TextField(project.title);
			int nextTab = GUILayout.Toolbar(tab, new[] { "Journey", "Style", "Files & export" });
			if (nextTab != tab) { tab = nextTab; scroll = Vector2.zero; GUI.FocusControl(null); }
			scroll = GUILayout.BeginScrollView(scroll);
			if (tab == 0) Journey();
			else if (tab == 1) Style();
			else Files();
			GUILayout.Space(12);
			GUI.enabled = true;
			foreach (var warning in plan.warnings) GUILayout.Label(warning);
			GUILayout.Label(message);
			GUILayout.EndScrollView();
			GUILayout.EndArea();
		}

		void Journey()
		{
			GUILayout.Label("Add a city, airport, sight or lat, lon");
			string input = GUILayout.TextField(query);
			if (query != input)
			{
				query = input;
				results = query.Trim().Length < 2 ? new List<PlaceResult>() : places.Search(query, 7);
			}
			addMode = (TransportMode)GUILayout.SelectionGrid((int)addMode, Modes, 4);
			foreach (var place in results)
			{
				if (!GUILayout.Button(place.DisplayLine)) continue;
				project.InsertStop(project.stops.Count, place.ToStop(), addMode);
				query = "";
				results = new List<PlaceResult>();
				GUI.FocusControl(null);
				dirty = true;
				break;
			}
			GUILayout.Space(10);
			for (int i = 0; i < project.stops.Count; i++)
			{
				var stop = project.stops[i];
				GUILayout.BeginHorizontal();
				GUILayout.Label((i + 1).ToString(), GUILayout.Width(22));
				string name = GUILayout.TextField(stop.name, GUILayout.MinWidth(60));
				if (name != stop.name) { stop.name = name; dirty = true; }
				bool up = GUILayout.Button("Up", GUILayout.Width(36));
				bool down = GUILayout.Button("Down", GUILayout.Width(50));
				bool remove = GUILayout.Button("X", GUILayout.Width(26));
				GUILayout.EndHorizontal();
				if (remove || up || down)
				{
					if (remove) project.RemoveStop(i);
					else project.MoveStop(i, up ? -1 : 1);
					dirty = true;
					break;
				}
				bool fireworks = GUILayout.Toggle(stop.fireworks, "Fireworks on arrival");
				if (fireworks != stop.fireworks) { stop.fireworks = fireworks; dirty = true; }
				if (i >= project.legs.Count) continue;
				var leg = project.legs[i];
				GUILayout.BeginVertical(GUI.skin.box);
				var mode = (TransportMode)GUILayout.SelectionGrid((int)leg.mode, Modes, 4);
				if (mode != leg.mode)
				{
					leg.mode = mode;
					leg.vehicleId = "";
					if (leg.pathSource != PathSource.Custom) ClearTrack(leg);
					dirty = true;
				}
				var model = library.Get(leg.vehicleId, mode);
				if (GUILayout.Button("Vehicle  /  " + model.name + "   >"))
				{
					var options = library.ForMode(mode);
					leg.vehicleId = options[(options.IndexOf(model) + 1) % options.Count].id;
					dirty = true;
				}
				GUILayout.Label("Caption (empty = vehicle name)");
				string caption = GUILayout.TextField(leg.caption ?? "");
				if (caption != leg.caption) { leg.caption = caption; dirty = true; }
				if (mode == TransportMode.Plane || mode == TransportMode.Train)
				{
					GUILayout.Label(mode == TransportMode.Plane ? "Flight number" : "Train number");
					string flight = GUILayout.TextField(leg.flightNumber ?? "");
					if (flight != leg.flightNumber) { leg.flightNumber = flight; dirty = true; }
				}
				leg.duration = Slider(leg.duration == 0 ? "Duration (auto)" : "Seconds", leg.duration, 0, 30);
				if (TransportModeInfo.UsesRoads(mode) && GUILayout.Button("Fetch road via OSRM (online)"))
					Fetch(leg, stop, project.stops[i + 1]);
				if (leg.path.Count > 0 && GUILayout.Button("Clear track  /  " + leg.pathInfo)) ClearTrack(leg);
				trackFile = GUILayout.TextField(trackFile);
				if (GUILayout.Button("Import GPX, KML, GeoJSON or CSV from path above"))
				{
					try
					{
						var points = TrackImporter.Parse(File.ReadAllText(trackFile), out string format);
						if (points.Count < 2) throw new InvalidDataException("Track needs two or more points.");
						leg.path = points;
						leg.pathInfo = format;
						leg.pathSource = PathSource.Custom;
						dirty = true;
					}
					catch (Exception e) { Report(e); }
				}
				GUILayout.EndVertical();
			}
		}

		void ClearTrack(RouteLeg leg)
		{
			leg.path.Clear();
			leg.pathInfo = "";
			leg.pathSource = PathSource.Auto;
			dirty = true;
		}

		void Fetch(RouteLeg leg, RouteStop a, RouteStop b)
		{
			fetching = true;
			message = "Fetching road geometry...";
			string profile = TransportModeInfo.RoutingProfile(leg.mode);
			StartCoroutine(RoadRouter.FetchRoute(new GeoPoint(a.lat, a.lon), new GeoPoint(b.lat, b.lon), profile,
				(points, error) =>
				{
					fetching = false;
					message = error ?? "Road loaded. Save the project to keep it.";
					if (points == null || points.Count < 2) return;
					leg.path = points;
					leg.pathInfo = "osrm-" + profile;
					leg.pathSource = PathSource.Road;
					dirty = true;
				}));
		}

		float Slider(string title, float value, float min, float max)
		{
			GUILayout.Label($"{title}   {value:0.##}");
			float next = GUILayout.HorizontalSlider(value, min, Mathf.Max(max, value));
			if (next == value) return value;
			dirty = true;
			return Mathf.Round(next * 100) / 100;
		}

		void Style()
		{
			var s = project.style;
			bool changed = GUI.changed;
			GUI.changed = false;
			s.cameraMode = (CameraMode)GUILayout.Toolbar((int)s.cameraMode, Cameras);
			s.cameraZoom = Slider("Camera distance", s.cameraZoom, .5f, 3);
			s.cameraTilt = Slider("Tilt", s.cameraTilt, 0, 1.5f);
			s.vehicleScale = Slider("Vehicle scale", s.vehicleScale, .25f, 3);
			s.speed = Slider("Travel speed", s.speed, .25f, 4);
			s.stayDuration = Slider("Stop seconds", s.stayDuration, .3f, 8);
			s.lineWidth = Slider("Line width", s.lineWidth, 1, 16);
			GUILayout.Label("Route colour (#RRGGBB)");
			s.lineColor = GUILayout.TextField(s.lineColor);
			s.showUpcomingRoute = GUILayout.Toggle(s.showUpcomingRoute, "Upcoming route");
			s.showCountryBorders = GUILayout.Toggle(s.showCountryBorders, "Country borders");
			s.showStopMarkers = GUILayout.Toggle(s.showStopMarkers, "Stop markers");
			s.showLabels = GUILayout.Toggle(s.showLabels, "Labels");
			s.showFlags = GUILayout.Toggle(s.showFlags, "Flags");
			s.darkLabels = GUILayout.Toggle(s.darkLabels, "Dark labels");
			s.keepVisitedLabels = GUILayout.Toggle(s.keepVisitedLabels, "Keep visited labels");
			s.labelScale = Slider("Label scale", s.labelScale, .5f, 2);
			dirty |= GUI.changed;
			GUI.changed |= changed;
		}

		void Files()
		{
			GUILayout.Label("Project path (.travel.json)");
			projectFile = GUILayout.TextField(projectFile);
			GUILayout.BeginHorizontal();
			bool save = GUILayout.Button("Save");
			bool load = GUILayout.Button("Open");
			bool sample = GUILayout.Button("Sample");
			bool reset = GUILayout.Button("New");
			GUILayout.EndHorizontal();
			GUILayout.BeginHorizontal();
			bool direct = GUILayout.Button("Asia to Oebisfelde");
			bool australia = GUILayout.Button("Via Australia");
			GUILayout.EndHorizontal();
			try
			{
				if (save)
				{
					File.WriteAllText(projectFile, project.ToJson());
					message = "Saved " + projectFile;
				}
				if (load || sample || reset || direct || australia)
				{
					if (reset) { Rebuild(new TravelProject()); message = "New journey"; }
					else if (direct || australia)
						LoadProject(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Sample),
							direct ? "Oebisfelde.travel.json" : "Australia.travel.json"));
					else LoadProject(sample ? Sample : projectFile);
					playing = false;
				}
			}
			catch (Exception e) { Report(e); }
			var settings = project.export;
			GUILayout.Space(14);
			GUILayout.Label("Output");
			var orientation = (OutputOrientation)GUILayout.Toolbar((int)settings.orientation, new[] { "Landscape", "Portrait" });
			var resolution = (OutputResolution)GUILayout.Toolbar((int)settings.resolution, new[] { "1080p", "4K" });
			dirty |= orientation != settings.orientation || resolution != settings.resolution;
			settings.orientation = orientation;
			settings.resolution = resolution;
			settings.format = (VideoFormat)GUILayout.SelectionGrid((int)settings.format, Formats, 2);
			GUILayout.Label($"Frames per second   {settings.fps}");
			settings.fps = Mathf.RoundToInt(GUILayout.HorizontalSlider(settings.fps, 12, 120));
			GUILayout.Label("Folder (blank for default)");
			settings.outputFolder = GUILayout.TextField(settings.outputFolder);
			GUILayout.Label("File name (blank for title)");
			settings.fileName = GUILayout.TextField(settings.fileName);
			GUILayout.Label("Optional audio file");
			settings.audioFile = GUILayout.TextField(settings.audioFile);
			if (GUILayout.Button("Export journey", GUILayout.Height(36)))
			{
				try { BeginExport(); }
				catch (Exception e) { Report(e); }
			}
		}
	}
}
