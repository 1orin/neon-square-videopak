// CityPak effect: rainbow spectrum. Brightness from the grayscale city is
// mapped onto a scrolling hue spectrum; _Kick nudges the hue on each kick.
Shader "CityPak/FxRainbow"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Amount ("Amount", Range(0, 1)) = 1
        _Bands ("Bands", Range(0.5, 6)) = 2
        _Speed ("Scroll Speed", Range(0, 1)) = 0.12
        _Kick ("Kick (beat)", Range(0, 1)) = 0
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
            half _Amount, _Bands, _Speed, _Kick;

            half4 frag (v2f_img i) : SV_Target
            {
                half4 col = tex2D(_MainTex, i.uv);
                half lum = dot(col.rgb, half3(0.299, 0.587, 0.114));
                half hue = frac(lum * _Bands + i.uv.y * 0.35 + i.uv.x * 0.15 + _Time.y * _Speed + _Kick * 0.2);
                half3 spec = saturate(abs(frac(hue + half3(0, 2.0 / 3, 1.0 / 3)) * 6 - 3) - 1);
                half3 rainbow = spec * (lum * 1.4 + 0.08);
                col.rgb = lerp(col.rgb, rainbow, _Amount);
                return col;
            }
            ENDCG
        }
    }
    Fallback Off
}
