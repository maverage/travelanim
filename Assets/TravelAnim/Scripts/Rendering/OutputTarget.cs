using UnityEngine;

namespace TravelAnim
{
	sealed class OutputTarget
	{
		public const int Layer = 31;
		public readonly Camera globe, overlay;
		public RenderTexture Image => globe.targetTexture;
		readonly Material composite;
		readonly Camera display;

		public OutputTarget(Camera camera, Transform parent)
		{
			globe = camera;
			globe.enabled = false;
			globe.cullingMask &= ~(1 << Layer);
			globe.layerCullDistances = new float[32];
			overlay = NewCamera("Travel overlay", parent, 1 << Layer, Color.clear);
			overlay.enabled = false;
			display = NewCamera("Studio background", parent, 0, new Color(.06f, .075f, .1f));
			composite = new Material(Resources.Load<Shader>("TravelAnim/Shaders/Composite"));
		}

		static Camera NewCamera(string name, Transform parent, int mask, Color background)
		{
			var cam = new GameObject(name).AddComponent<Camera>();
			cam.transform.SetParent(parent, false);
			cam.cullingMask = mask;
			cam.clearFlags = CameraClearFlags.SolidColor;
			cam.backgroundColor = background;
			cam.allowHDR = false;
			return cam;
		}

		public void Resize(Vector2Int size)
		{
			if (Image && Image.width == size.x && Image.height == size.y) return;
			Release(globe);
			Release(overlay);
			globe.aspect = overlay.aspect = (float)size.x / size.y;
			globe.targetTexture = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32);
			var desc = globe.targetTexture.descriptor;
			desc.msaaSamples = 4;
			desc.msaaSamples = SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc);
			overlay.targetTexture = new RenderTexture(desc);
		}

		public void Render()
		{
			overlay.transform.SetPositionAndRotation(globe.transform.position, globe.transform.rotation);
			overlay.fieldOfView = globe.fieldOfView;
			overlay.nearClipPlane = globe.nearClipPlane;
			overlay.farClipPlane = globe.farClipPlane;
			var old = RenderTexture.active;
			try
			{
				globe.Render();
				Canvas.ForceUpdateCanvases();
				overlay.Render();
				Graphics.Blit(overlay.targetTexture, Image, composite);
			}
			finally { RenderTexture.active = old; }
		}

		static void Release(Camera camera)
		{
			if (!camera || !camera.targetTexture) return;
			var rt = camera.targetTexture;
			camera.targetTexture = null;
			rt.Release();
			Object.Destroy(rt);
		}

		public void Dispose()
		{
			Release(globe);
			Release(overlay);
			if (globe) globe.enabled = true;
			Object.Destroy(composite);
			if (overlay) Object.Destroy(overlay.gameObject);
			if (display) Object.Destroy(display.gameObject);
		}

		public static bool Visible(Camera camera, Vector3 point, float radius)
		{
			Vector3 ray = camera.transform.position - point;
			float t = Mathf.Clamp01(-Vector3.Dot(point, ray) / Mathf.Max(.00001f, ray.sqrMagnitude));
			return (point + t * ray).sqrMagnitude >= radius * radius;
		}
	}
}
