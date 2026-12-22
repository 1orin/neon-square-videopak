// CityPak effect: strobe. Every snare flashes the frame to white and inverts
// it for a moment. _Snare (0..1) is driven by the snare track.
Shader "CityPak/FxStrobe"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Snare ("Snare (beat)", Range(0, 1)) = 0
        _Strength ("Strength", Range(0, 1)) = 0.85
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
            half _Snare, _Strength;

            half4 frag (v2f_img i) : SV_Target
            {
                half4 c = tex2D(_MainTex, i.uv);
                half f = saturate(_Snare * _Strength);
                // Peak of the hit: white flash; tail: a quick negative.
                half3 flash = lerp(1 - c.rgb, half3(1, 1, 1), saturate(f * 2 - 1));
                c.rgb = lerp(c.rgb, flash, saturate(f * 1.5));
                return c;
            }
            ENDCG
        }
    }
    Fallback Off
}
