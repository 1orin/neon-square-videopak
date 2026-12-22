// CityPak wet ground: a semi-transparent street/plaza surface drawn over a
// mirrored (upside-down) copy of the nearby city, so the city shows through
// as a reflection. More mirror-like at grazing angles.
// Texture is mapped in world space, so any number of ground quads line up.
Shader "CityPak/WetGround"
{
    Properties
    {
        _MainTex ("Albedo", 2D) = "white" {}
        _TexScale ("Texture Scale (per metre)", Float) = 0.05
        _Gray ("Gray Level", Range(0, 2)) = 0.5
        _Contrast ("Contrast", Range(0.5, 2)) = 1.15
        _Reflect ("Reflectivity (looking down)", Range(0, 1)) = 0.12
        _Grazing ("Extra Reflectivity at Grazing Angles", Range(0, 1)) = 0.35
        _FogColor ("Fog Color", Color) = (0.06, 0.06, 0.07, 1)
        _FogStart ("Fog Start", Float) = 150
        _FogEnd ("Fog End", Float) = 480
    }

    SubShader
    {
        Tags { "Queue"="Transparent-10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite On

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _TexScale;
            half _Gray, _Contrast, _Reflect, _Grazing;
            half4 _FogColor;
            float _FogStart, _FogEnd;

            struct v2f { float4 pos : SV_POSITION; float3 wpos : TEXCOORD0; };

            v2f vert (float4 vertex : POSITION)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(vertex);
                o.wpos = mul(unity_ObjectToWorld, vertex).xyz;
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                float2 xz = i.wpos.xz;
                half4 tex = tex2D(_MainTex, xz * _TexScale);
                half lum = dot(tex.rgb, half3(0.299, 0.587, 0.114));
                lum = saturate((lum - 0.5) * _Contrast + 0.5) * _Gray;
                half3 col = lum.xxx;

                float3 v = normalize(_WorldSpaceCameraPos - i.wpos);
                half fres = pow(1 - saturate(v.y), 3);
                half refl = saturate(_Reflect + fres * _Grazing);

                half fog = saturate((length(xz) - _FogStart) / max(_FogEnd - _FogStart, 1));
                col = lerp(col, _FogColor.rgb, fog);
                return half4(col, 1 - refl);
            }
            ENDCG
        }
    }
    Fallback Off
}
