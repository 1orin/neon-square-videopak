// CityPak sky: a dark dome behind the city that flashes on the beat.
// _Kick and _Snare (0..1) are driven by the Lights Patch.
// The flash is strongest just above the skyline and fades towards the top,
// with a soft cloudy break-up so it reads like light bouncing off low cloud.
Shader "CityPak/Sky"
{
    Properties
    {
        _BaseColor ("Night Color", Color) = (0.055, 0.055, 0.065, 1)
        _KickColor ("Kick Flash Color", Color) = (0.85, 0.85, 0.9, 1)
        _SnareColor ("Snare Flash Color", Color) = (0.9, 0.95, 1, 1)
        _KickAmount ("Kick Strength", Range(0, 1)) = 0.12
        _SnareAmount ("Snare Strength", Range(0, 1)) = 0.4
        _Kick ("Kick (beat)", Range(0, 1)) = 0
        _Snare ("Snare (beat)", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" }
        Cull Front
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            half4 _BaseColor, _KickColor, _SnareColor;
            half _KickAmount, _SnareAmount, _Kick, _Snare;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            v2f vert (float4 vertex : POSITION)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(vertex);
                o.dir = vertex.xyz;
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                // abs: the lower half mirrors the upper, for the wet-street reflection.
                half up = abs(d.y);
                // Brightest just above the horizon, fading up and below ground.
                half band = saturate(up * 6) * (1 - up * 0.75);
                // Cheap cloud break-up from the view direction.
                half clouds = 0.65 + 0.35 * sin(d.x * 9 + sin(d.z * 7) * 2) * sin(d.z * 11 + up * 5);
                half3 col = _BaseColor.rgb
                    + _KickColor.rgb * (_Kick * _KickAmount * band)
                    + _SnareColor.rgb * (_Snare * _SnareAmount * band * clouds);
                return half4(col, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
