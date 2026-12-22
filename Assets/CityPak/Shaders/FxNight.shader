// CityPak effect: inverted "night mode". The image is inverted and given a
// cool tint, so the black sky turns pale and lit windows turn into dark holes.
Shader "CityPak/FxNight"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Amount ("Amount", Range(0, 1)) = 1
        _Tint ("Tint", Color) = (0.78, 0.9, 1, 1)
        _Contrast ("Contrast", Range(0.5, 2)) = 1.2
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
            half _Amount, _Contrast;
            half4 _Tint;

            half4 frag (v2f_img i) : SV_Target
            {
                half4 c = tex2D(_MainTex, i.uv);
                half3 inv = saturate((1 - c.rgb - 0.5) * _Contrast + 0.5) * _Tint.rgb;
                c.rgb = lerp(c.rgb, inv, _Amount);
                return c;
            }
            ENDCG
        }
    }
    Fallback Off
}
