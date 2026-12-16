// Composites the (premultiplied) overlay render target over the globe render.
Shader "Hidden/TravelAnim/Composite"
{
	Properties
	{
		_MainTex ("Overlay", 2D) = "black" {}
	}
	SubShader
	{
		Cull Off
		ZWrite Off
		ZTest Always
		Blend One OneMinusSrcAlpha

		Pass
		{
			CGPROGRAM
			#pragma vertex vert_img
			#pragma fragment frag
			#include "UnityCG.cginc"

			sampler2D _MainTex;

			fixed4 frag(v2f_img i) : SV_Target
			{
				return tex2D(_MainTex, i.uv);
			}
			ENDCG
		}
	}
}
