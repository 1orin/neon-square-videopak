// CityPak effect: 1-bit ordered dither with a brightness gain, so the dark
// city still breaks up into a readable black/white pixel pattern.
Shader "CityPak/FxDither"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Gain ("Gain", Range(0.5, 6)) = 3
        _PixelSize ("Pixel Size", Range(1, 8)) = 3
        _Dark ("Dark", Color) = (0, 0, 0, 1)
        _Light ("Light", Color) = (0.92, 0.94, 0.9, 1)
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
            float4 _MainTex_TexelSize;
            half _Gain, _PixelSize;
            half4 _Dark, _Light;

            // 4x4 Bayer threshold from the pixel position.
            float bayer4(float2 p)
            {
                p = fmod(p, 4);
                float2 a = fmod(p, 2), b = floor(p / 2);
                // 2x2 Bayer [0 2; 3 1], nested once for 4x4.
                float v = 4 * (2 * a.x * (1 - a.y) + 3 * a.y * (1 - a.x) + a.x * a.y)
                        + (2 * b.x * (1 - b.y) + 3 * b.y * (1 - b.x) + b.x * b.y);
                return (v + 0.5) / 16;
            }

            half4 frag (v2f_img i) : SV_Target
            {
                float2 px = floor(i.uv * _MainTex_TexelSize.zw / _PixelSize);
                float2 uv = (px + 0.5) * _PixelSize * _MainTex_TexelSize.xy;
                half lum = dot(tex2D(_MainTex, uv).rgb, half3(0.299, 0.587, 0.114));
                lum = saturate(lum * _Gain);
                return lum > bayer4(px) ? _Light : _Dark;
            }
            ENDCG
        }
    }
    Fallback Off
}
