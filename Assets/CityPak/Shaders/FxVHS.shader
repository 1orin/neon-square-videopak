// CityPak effect: VHS tape layer (used with Kino Tube + Kino Analog Glitch).
// Washed-out colour, lifted blacks, tape noise, and the wobbly tracking band
// that crawls up from the bottom of the frame.
Shader "CityPak/FxVHS"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Noise ("Tape Noise", Range(0, 0.3)) = 0.08
        _Band ("Tracking Band", Range(0, 1)) = 0.6
        _Wash ("Wash Out", Range(0, 1)) = 0.35
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            half _Noise, _Band, _Wash;

            float rand(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

            half4 frag (v2f_img i) : SV_Target
            {
                float t = _Time.y;
                float2 uv = i.uv;

                // Tracking band: a strip near the bottom that slowly crawls up.
                float bandY = frac(t * 0.07) * 0.25;
                float inBand = saturate(1 - abs(uv.y - bandY) * 40) * _Band;
                uv.x += (rand(float2(floor(uv.y * 240), floor(t * 30))) - 0.5) * 0.03 * inBand;
                // The very bottom lines of a tape frame are always torn.
                float bottom = saturate((0.03 - uv.y) * 60) * _Band;
                uv.x += sin(uv.y * 300 + t * 40) * 0.01 * bottom;

                half4 c = tex2D(_MainTex, uv);

                // Wash out: lift blacks, soften contrast, slight warm tint.
                half lum = dot(c.rgb, half3(0.299, 0.587, 0.114));
                c.rgb = lerp(c.rgb, lerp(lum.xxx, c.rgb, 0.6), _Wash);
                c.rgb = c.rgb * (1 - _Wash * 0.25) + _Wash * half3(0.07, 0.06, 0.05);

                // Noise, stronger in the band.
                float n = rand(uv * float2(640, 360) + frac(t) * 91.7);
                c.rgb += (n - 0.5) * (_Noise + inBand * 0.5 + bottom * 0.4);
                return c;
            }
            ENDCG
        }
    }
    Fallback Off
}
