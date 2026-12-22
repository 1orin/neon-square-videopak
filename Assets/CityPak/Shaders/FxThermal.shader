// CityPak effect: thermal camera. Brightness is remapped onto a heat
// gradient: black > deep blue > magenta > orange > yellow > white.
Shader "CityPak/FxThermal"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Gain ("Gain", Range(0.5, 3)) = 1.4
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
            half _Gain;

            half3 heat(half t)
            {
                half3 c0 = half3(0.0, 0.0, 0.02), c1 = half3(0.1, 0.0, 0.45), c2 = half3(0.75, 0.0, 0.6);
                half3 c3 = half3(1.0, 0.45, 0.0), c4 = half3(1.0, 0.95, 0.2), c5 = half3(1.0, 1.0, 1.0);
                t = saturate(t) * 5;
                half3 a = t < 1 ? c0 : t < 2 ? c1 : t < 3 ? c2 : t < 4 ? c3 : c4;
                half3 b = t < 1 ? c1 : t < 2 ? c2 : t < 3 ? c3 : t < 4 ? c4 : c5;
                return lerp(a, b, frac(min(t, 4.999)));
            }

            half4 frag (v2f_img i) : SV_Target
            {
                half4 c = tex2D(_MainTex, i.uv);
                half lum = dot(c.rgb, half3(0.299, 0.587, 0.114));
                return half4(heat(lum * _Gain), c.a);
            }
            ENDCG
        }
    }
    Fallback Off
}
