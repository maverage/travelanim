using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TravelAnim
{
	sealed class LabelOverlay
	{
		readonly RectTransform root;
		readonly List<(RectTransform anchor, RectTransform card, RectTransform pointer)> labels =
			new List<(RectTransform, RectTransform, RectTransform)>();
		readonly List<Rect> occupied = new List<Rect>();
		readonly List<RectTransform> dots = new List<RectTransform>();
		readonly List<Image> sparks = new List<Image>();
		RectTransform fireworks;
		Text credit;
		readonly Material material = new Material(Resources.Load<Shader>("TravelAnim/Shaders/OverlayUI"));
		readonly Font font = Resources.GetBuiltinResource<Font>("Arial.ttf");
		readonly Texture2D texture = new Texture2D(32, 32, TextureFormat.RGBA32, false);
		readonly Sprite rounded;

		public LabelOverlay(Camera camera, Transform parent)
		{
			root = MakeRect("Stops", parent, 0, 0);
			var canvas = root.gameObject.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceCamera;
			canvas.worldCamera = camera;
			canvas.planeDistance = 1;
			for (int y = 0; y < 32; y++)
			for (int x = 0; x < 32; x++)
			{
				float d = new Vector2(x - 15.5f, y - 15.5f).magnitude;
				texture.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(16 - d)));
			}
			texture.Apply();
			rounded = Sprite.Create(texture, new Rect(0, 0, 32, 32), Vector2.one * .5f,
				100, 0, SpriteMeshType.FullRect, Vector4.one * 15);
		}

		static RectTransform MakeRect(string name, Transform parent, float width, float height)
		{
			var obj = new GameObject(name, typeof(RectTransform)) { layer = OutputTarget.Layer };
			var rect = (RectTransform)obj.transform;
			rect.SetParent(parent, false);
			rect.sizeDelta = new Vector2(width, height);
			return rect;
		}

		T AddGraphic<T>(RectTransform rect, Color color) where T : Graphic
		{
			var graphic = rect.gameObject.AddComponent<T>();
			graphic.material = material;
			graphic.color = color;
			graphic.raycastTarget = false;
			return graphic;
		}

		public void Build(RoutePlan plan)
		{
			foreach (Transform child in root)
			{
				child.gameObject.SetActive(false);
				Object.Destroy(child.gameObject);
			}
			labels.Clear();
			dots.Clear();
			credit = null;
			sparks.Clear();
			fireworks = null;
			if (plan.project.stops.Exists(stop => stop.fireworks))
			{
				fireworks = MakeRect("Fireworks", root, 0, 0);
				for (int i = 0; i < 96; i++)
					sparks.Add(AddGraphic<Image>(MakeRect("Spark", fireworks, 4, 22), Color.white));
			}
			var style = plan.project.style;
			Color ink = new Color(.07f, .1f, .16f);
			Color paper = style.darkLabels ? ink : Color.white;
			ColorUtility.TryParseHtmlString(style.lineColor, out Color accent);
			foreach (var stop in plan.project.stops)
			{
				var dot = MakeRect("Pin", root, 16, 16);
				AddGraphic<Image>(dot, accent).sprite = rounded;
				dots.Add(dot);
				var label = MakeRect("Label", root, 0, 0);
				var pointer = MakeRect("Pointer", label, 18, 18);
				pointer.localRotation = Quaternion.Euler(0, 0, 45);
				pointer.anchoredPosition = Vector2.up * 24;
				AddGraphic<Image>(pointer, paper);
				var panel = MakeRect("Card", label, 0, 78);
				panel.anchoredPosition = Vector2.up * 63;
				labels.Add((label, panel, pointer));
				var bg = AddGraphic<Image>(panel, paper);
				bg.sprite = rounded;
				bg.type = Image.Type.Sliced;
				string title = string.IsNullOrEmpty(stop.labelTitle) ? stop.name : stop.labelTitle;
				string country = string.IsNullOrEmpty(stop.labelSubtitle) ? stop.country : stop.labelSubtitle;
				bool two = style.showCountry && !string.IsNullOrEmpty(country);
				var flag = style.showFlags ? FlagLibrary.Get(stop.countryCode) : null;
				float inset = flag ? 92 : 16;
				float width = 70;
				void Line(string value, int size, float y)
				{
					var rect = MakeRect("Text", panel, 370, 38);
					rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, .5f);
					rect.anchoredPosition = new Vector2(inset, y);
					var text = AddGraphic<Text>(rect, style.darkLabels ? Color.white : ink);
					text.font = font;
					text.fontStyle = FontStyle.Bold;
					text.fontSize = size;
					text.supportRichText = false;
					text.alignment = TextAnchor.MiddleLeft;
					text.text = style.uppercaseLabels ? value.ToUpperInvariant() : value;
					width = Mathf.Max(width, Mathf.Min(370, text.preferredWidth + 4));
					text.resizeTextForBestFit = true;
					text.resizeTextMinSize = 10;
					text.resizeTextMaxSize = size;
				}
				Line(title, 29, two ? 12 : 0);
				if (two) Line(country, 19, -15);
				panel.sizeDelta = new Vector2(width + inset + 16, 78);
				if (flag)
				{
					var icon = MakeRect("Flag", panel, 62, 42);
					icon.anchoredPosition = Vector2.right * (47 - panel.sizeDelta.x * .5f);
					AddGraphic<RawImage>(icon, Color.white).texture = flag;
				}
			}
		}

		public void Draw(Camera cam, RoutePlan plan, FrameState state)
		{
			var style = plan.project.style;
			float pixel = Mathf.Min(cam.pixelWidth, cam.pixelHeight) / 1080f;
			if (fireworks != null)
			{
				var segment = state.segment;
				bool active = segment != null && segment.type == SegmentType.Stay &&
					plan.project.stops[segment.stopIndex].fireworks;
				fireworks.gameObject.SetActive(active);
				if (active) DrawFireworks(state.time - segment.start, segment.duration, pixel, cam.pixelWidth);
			}
			occupied.Clear();
			// Give the newest arrival priority. Rebuild from scratch on each seek.
			for (int i = labels.Count - 1; i >= 0; i--)
			{
				var point = plan.stopDirs[i] * (plan.stopRadius[i] + .04f);
				var screen = cam.WorldToScreenPoint(point);
				bool visible = screen.z > cam.nearClipPlane && screen.x >= 0 && screen.x <= cam.pixelWidth &&
					screen.y >= 0 && screen.y <= cam.pixelHeight && OutputTarget.Visible(cam, point, plan.worldRadius);
				float fade = Mathf.Clamp01(Mathf.Min(state.time - plan.labelAppear[i], plan.labelDisappear[i] - state.time) * 4);
				bool visited = i < plan.legs.Count && state.time > plan.legs[i].startTime;
				Vector2 pos = new Vector2(screen.x - cam.pixelWidth * .5f, screen.y - cam.pixelHeight * .5f);
				dots[i].gameObject.SetActive(visible && style.showStopMarkers && state.time >= plan.labelAppear[i]);
				var label = labels[i];
				dots[i].anchoredPosition = label.anchor.anchoredPosition = pos;
				dots[i].localScale = Vector3.one * pixel;
				float scale = pixel * style.labelScale * (visited && style.keepVisitedLabels ? .75f : 1);
				bool show = visible && fade > 0 && style.showLabels && plan.project.stops[i].showLabel && scale > 0 &&
					Place(label.card, label.pointer, pos, scale, cam.pixelWidth, cam.pixelHeight, 8 * pixel);
				label.anchor.gameObject.SetActive(show);
				label.anchor.localScale = Vector3.one * (scale * fade);
			}
		}

		// Derive every spark from timeline time, including after a backwards seek.
		void DrawFireworks(float time, float duration, float pixel, int width)
		{
			for (int i = 0; i < sparks.Count; i++)
			{
				int group = i / 32;
				float clock = time - group * .4f;
				int cycle = Mathf.FloorToInt(clock / 1.2f);
				float age = clock - cycle * 1.2f;
				var spark = sparks[i];
				spark.enabled = clock >= 0;
				if (!spark.enabled) continue;
				int burst = cycle * 3 + group;
				float angle = i * (360f / 32) + burst * 17;
				float radius = (1 - Mathf.Exp(-2.6f * age)) * (i % 2 == 0 ? 170 : 115);
				var rotation = Quaternion.Euler(0, 0, angle);
				float x = (burst % 2 == 0 ? -1 : 1) * width * .29f;
				float y = (190 + burst * 73 % 165 - 95 * age * age) * pixel;
				var rect = spark.rectTransform;
				rect.anchoredPosition = new Vector2(x, y) + (Vector2)(rotation * Vector3.up) * (radius * pixel);
				rect.localRotation = rotation;
				rect.localScale = Vector3.one * pixel;
				Color color = burst % 3 == 0 ? new Color(1, .84f, .31f) :
					burst % 3 == 1 ? new Color(.43f, 1, .91f) : new Color(1, .5f, .55f);
				color.a = Mathf.Clamp01(Mathf.Min(1.2f - age, duration - time) * 2);
				spark.color = color;
			}
		}

		// Reserve the full card throughout pop-in so neighbours do not move as it grows.
		bool Place(RectTransform card, RectTransform pointer, Vector2 pin, float scale, int width, int height, float margin)
		{
			float half = card.sizeDelta.x * scale * .5f;
			float bound = width * .5f - half - margin;
			if (bound < 0) return false;
			float x = Mathf.Clamp(pin.x, -bound, bound);
			if (Mathf.Abs(pin.x - x) > half - 18 * scale) return false;
			for (int side = 1; side >= -1; side -= 2)
			{
				float y = pin.y + side * 63 * scale;
				if (Mathf.Abs(y) + 39 * scale + margin > height * .5f) continue;
				var bounds = new Rect(x - half - margin, y - 51 * scale - margin,
					2 * (half + margin), 102 * scale + 2 * margin);
				bool blocked = false;
				foreach (var other in occupied)
					if (other.Overlaps(bounds)) { blocked = true; break; }
				if (blocked) continue;
				occupied.Add(bounds);
				card.anchoredPosition = new Vector2((x - pin.x) / scale, side * 63);
				pointer.anchoredPosition = Vector2.up * (side * 24);
				return true;
			}
			return false;
		}

		// Attribution for imagery, embedded in the video while it is shown (CC BY).
		public void ShowCredit(string value)
		{
			if (string.IsNullOrEmpty(value))
			{
				if (credit) credit.gameObject.SetActive(false);
				return;
			}
			if (!credit)
			{
				var rect = MakeRect("Credit", root, 1400, 24);
				rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1, 0);
				credit = AddGraphic<Text>(rect, Color.white);
				credit.font = font;
				credit.fontStyle = FontStyle.Bold;
				credit.supportRichText = false;
				credit.alignment = TextAnchor.LowerRight;
				credit.horizontalOverflow = HorizontalWrapMode.Wrap;
				var outline = credit.gameObject.AddComponent<Outline>();
				outline.effectColor = new Color(.05f, .13f, .2f, .85f);
			}
			var canvas = (RectTransform)root;
			float pixel = Mathf.Min(canvas.rect.width, canvas.rect.height) / 1080f;
			var box = credit.rectTransform;
			box.sizeDelta = new Vector2(canvas.rect.width - 40 * pixel, 48 * pixel);
			box.anchoredPosition = new Vector2(-16 * pixel, 14 * pixel);
			credit.fontSize = Mathf.RoundToInt(15 * pixel);
			credit.text = value;
			credit.gameObject.SetActive(true);
			credit.transform.SetAsLastSibling();
		}

		public void Dispose()
		{
			Object.Destroy(rounded);
			Object.Destroy(texture);
			Object.Destroy(material);
		}
	}
}
