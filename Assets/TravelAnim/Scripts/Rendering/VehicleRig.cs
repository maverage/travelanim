using System.Collections.Generic;
using UnityEngine;

namespace TravelAnim
{
	sealed class VehicleRig
	{
		readonly Dictionary<VehicleDef, VehicleInstance> pool = new Dictionary<VehicleDef, VehicleInstance>();
		readonly VehicleLibrary library;
		readonly Transform parent;
		VehicleInstance current;

		public VehicleRig(VehicleLibrary library, Transform parent)
		{
			this.library = library;
			this.parent = parent;
		}

		public void Draw(Camera camera, RoutePlan plan, FrameState frame)
		{
			var leg = frame.vehicleLeg < 0 ? null : plan.legs[frame.vehicleLeg];
			if (current != null && current.def != leg?.vehicle)
			{
				current.SetActive(false);
				current = null;
			}
			if (leg?.vehicle == null) return;
			if (!pool.TryGetValue(leg.vehicle, out current))
				pool.Add(leg.vehicle, current = library.Spawn(leg.vehicle, parent, OutputTarget.Layer));
			current.SetActive(true);
			var style = plan.project.style;
			float depth = camera.WorldToScreenPoint(leg.Position(frame.vehicleProgress, 0)).z;
			float size = style.cameraMode == CameraMode.ThirdPerson ? .64f :
				.075f * 2 * depth * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * .5f) * Mathf.Min(1, camera.aspect);
			size *= style.vehicleScale * frame.vehicleScale * leg.vehicle.size;
			float offset = 0;
			for (int i = 0; i < current.parts.Count; i++)
			{
				if (i > 0) offset += size * (.5f * (current.partLengths[i - 1] + current.partLengths[i]) + leg.vehicle.gap);
				float p = leg.OffsetProgress(frame.vehicleProgress, offset, plan.worldRadius);
				var part = current.parts[i];
				Vector3 pos = leg.Position(Mathf.Clamp01(p), .04f);
				part.gameObject.SetActive(p >= 0 && size > 0 && OutputTarget.Visible(camera, pos, plan.worldRadius));
				if (!part.gameObject.activeSelf) continue;
				Vector3 forward = CameraDirector.Forward(leg, p);
				if (leg.air && leg.totalAngle > .00001f)
					forward += pos.normalized * (leg.arcHeight * Mathf.PI * Mathf.Cos(Mathf.PI * p) / (leg.totalAngle * pos.magnitude));
				part.SetPositionAndRotation(pos, Quaternion.LookRotation(forward, pos.normalized));
				part.localScale = Vector3.one * size;
			}
		}
	}
}
