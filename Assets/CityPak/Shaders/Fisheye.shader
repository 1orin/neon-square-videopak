// CityPak fisheye: barrel distortion for the top-down camera.
// Used through videolab's ImageEffect component (Videolab/Scripts/ImageEffect.cs).
// The centre is magnified and the edges squeezed, so the surrounding blocks
// curve away around the square. The corners stay on screen at any strength.
Shader "CityPak/Fisheye"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Strength ("Strength", Range(0, 3)) = 1.2
        _Vignette ("Edge Darkening", Range(0, 1)) = 0.35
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
            half _Strength, _Vignette;

            half4 frag (v2f_img i) : SV_Target
            {
                float aspect = _MainTex_TexelSize.z / _MainTex_TexelSize.w;
                float2 p = i.uv - 0.5;
                float2 pa = p * float2(aspect, 1);
                float r2 = dot(pa, pa);
                float maxR2 = 0.25 * (aspect * aspect + 1);
                float s = (1 + _Strength * r2) / (1 + _Strength * maxR2);
                half4 col = tex2D(_MainTex, 0.5 + p * s);
                col.rgb *= 1 - _Vignette * saturate(r2 / maxR2);
                return col;
            }
            ENDCG
        }
    }
    Fallback Off
}
