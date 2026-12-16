// Screen-space route ribbon. Geometry (width, feathering, globe occlusion) is built on the CPU,
// so the shader only needs vertex colours and optional dashes.
// uv.x = dash coordinate (one dash period per unit), uv.y = 1 for dashed segments.
Shader "TravelAnim/RouteLine"
{
	Properties
	{
		_DashFill ("Dash Fill", Range(0.05, 0.95)) = 0.55
	}
	SubShader
	{
		Tags { "Queue" = "Transparent+100" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
		Cull Off
		ZWrite Off
		ZTest LEqual
		// Colour premultiplied on transparent black, alpha accumulated correctly for later compositing
		Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#include "UnityCG.cginc"

			float _DashFill;

			struct appdata
			{
				float4 vertex : POSITION;
				float4 color : COLOR;
				float2 uv : TEXCOORD0;
			};

			struct v2f
			{
				float4 pos : SV_POSITION;
				float4 color : COLOR;
				float2 uv : TEXCOORD0;
			};

			v2f vert(appdata v)
			{
				v2f o;
				o.pos = UnityObjectToClipPos(v.vertex);
				o.color = v.color;
				o.uv = v.uv;
				return o;
			}

			float4 frag(v2f i) : SV_Target
			{
				float4 col = i.color;
				if (i.uv.y > 0.5)
				{
					float f = frac(i.uv.x);
					// Soft dash edges (antialiased in screen space)
					float w = max(fwidth(i.uv.x), 1e-4);
					float dash = smoothstep(0, w, f) * (1 - smoothstep(_DashFill - w, _DashFill, f));
					col.a *= dash;
				}
				clip(col.a - 0.002);
				return col;
			}
			ENDCG
		}
	}
}
