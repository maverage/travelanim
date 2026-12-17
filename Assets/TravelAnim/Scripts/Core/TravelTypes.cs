namespace TravelAnim
{
	/// <summary>How a leg of the journey is travelled. Determines path generation and the default vehicle.</summary>
	public enum TransportMode
	{
		Plane,
		Helicopter,
		Car,
		Bus,
		Train,
		Ship,
		Bicycle,
		Walk,
		Motorbike
	}

	public enum CameraMode
	{
		/// <summary>Tilted overview shots that zoom in and out depending on leg length (like a documentary map animation).</summary>
		Cinematic,
		/// <summary>Chase camera behind the vehicle.</summary>
		ThirdPerson,
		/// <summary>North-up map view from above.</summary>
		TopDown
	}

	public enum OutputOrientation
	{
		Landscape,
		Portrait
	}

	public enum OutputResolution
	{
		FullHD,
		UltraHD4K
	}

	public enum VideoFormat
	{
		MP4_H264,
		MP4_H265,
		MOV_ProRes,
		PNG_Sequence
	}

	/// <summary>Where the geometry of a leg comes from.</summary>
	public enum PathSource
	{
		/// <summary>Chosen from the transport mode: arcs for flights, water routing for ships, cached road geometry or straight lines otherwise.</summary>
		Auto,
		/// <summary>Great-circle line along the ground.</summary>
		Straight,
		/// <summary>Road/cycle/foot routing (fetched online via OSRM, cached in the project file).</summary>
		Road,
		/// <summary>Route over water that avoids land.</summary>
		Sea,
		/// <summary>Use the points stored in the leg (e.g. imported GPX track).</summary>
		Custom
	}

	public enum PlaceKind
	{
		City,
		Airport,
		Landmark,
		Coordinate,
		Custom
	}

	public enum SegmentType
	{
		Intro,
		Stay,
		Travel,
		Outro
	}

	public static class TransportModeInfo
	{
		public static bool IsAir(TransportMode m) => m == TransportMode.Plane || m == TransportMode.Helicopter;
		public static bool IsWater(TransportMode m) => m == TransportMode.Ship;
		public static bool UsesRoads(TransportMode m) => m == TransportMode.Car || m == TransportMode.Bus || m == TransportMode.Bicycle || m == TransportMode.Walk || m == TransportMode.Motorbike;

		/// <summary>OSRM profile used for road routing.</summary>
		public static string RoutingProfile(TransportMode m)
		{
			switch (m)
			{
				case TransportMode.Bicycle: return "bike";
				case TransportMode.Walk: return "foot";
				default: return "car";
			}
		}

		public static string DisplayName(TransportMode m)
		{
			switch (m)
			{
				case TransportMode.Plane: return "Plane";
				case TransportMode.Helicopter: return "Heli";
				case TransportMode.Car: return "Car";
				case TransportMode.Bus: return "Bus";
				case TransportMode.Train: return "Train";
				case TransportMode.Ship: return "Ship";
				case TransportMode.Bicycle: return "Bike";
				case TransportMode.Walk: return "Walk";
			}
			return m.ToString();
		}

		/// <summary>Relative travel duration factor (auto timing).</summary>
		public static float DurationFactor(TransportMode m)
		{
			switch (m)
			{
				case TransportMode.Plane: return 1f;
				case TransportMode.Helicopter: return 1f;
				case TransportMode.Ship: return 1.15f;
				case TransportMode.Walk: return 1.1f;
				case TransportMode.Bicycle: return 1.05f;
				default: return 1f;
			}
		}
	}
}
