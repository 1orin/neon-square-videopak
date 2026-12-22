// CityPak light pool: a soft additive pool of light on the ground under a
// street lamp. _Glow (0..1) is driven by the kick in the Lights Patch.
Shader "CityPak/LightPool"
{
    Properties
    {
        _GlowColor ("Color", Color) = (1, 0.97, 0.9, 1)
        _Intensity ("Intensity", Range(0, 2)) = 0.8
        _Glow ("Glow (beat)", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            half4 _GlowColor;
            half _Intensity, _Glow;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert (float4 vertex : POSITION, float2 uv : TEXCOORD0)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(vertex);
                o.uv = uv * 2 - 1;
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                half r = saturate(1 - dot(i.uv, i.uv));
                return half4(_GlowColor.rgb * (r * r * _Intensity * _Glow), 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
