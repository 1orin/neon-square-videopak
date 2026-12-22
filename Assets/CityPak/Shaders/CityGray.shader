// CityPak: grayscale, unlit-style city shader for phones.
// - Converts the albedo texture to luminance (the "desaturated" city).
// - Fixed fake sun + ambient shading from the normal (no real lights, no shadows).
// - Custom distance fog (does not depend on the scene's fog settings).
// - Optional window glow: a world-space hash decides which windows light up,
//   so raising _Glow (0..1) switches on more windows. Driven by Klak patches.
Shader "CityPak/City"
{
    Properties
    {
        _MainTex ("Albedo", 2D) = "white" {}
        _Gray ("Gray Level", Range(0, 2)) = 1
        _Contrast ("Contrast", Range(0.5, 2)) = 1.15
        _LightDir ("Fake Sun Dir", Vector) = (0.4, 0.8, 0.3, 0)
        _Ambient ("Ambient", Range(0, 1)) = 0.45

        [Toggle(CITY_GLOW)] _UseGlow ("Window Glow", Float) = 0
        _GlowMask ("Glow Mask (R)", 2D) = "white" {}
        _GlowColor ("Glow Color", Color) = (1, 0.95, 0.85, 1)
        _GlowBoost ("Glow Boost", Range(0, 8)) = 2.5
        _Glow ("Glow (beat)", Range(0, 1)) = 0
        _Glow2 ("Glow 2 (second track)", Range(0, 1)) = 0
        _Scatter ("Scatter (0 = all fade together)", Range(0, 1)) = 1
        _Base ("Always-on windows", Range(0, 1)) = 0.12
        _CellSize ("Window Cell Size", Float) = 3
        _AlbedoInGlow ("Albedo In Glow", Range(0, 1)) = 0.5

        [Toggle(CITY_CUTOUT)] _UseCutout ("Alpha Cutout", Float) = 0
        _Cutoff ("Cutoff", Range(0, 1)) = 0.5

        _FogColor ("Fog Color", Color) = (0.06, 0.06, 0.07, 1)
        _FogStart ("Fog Start", Float) = 150
        _FogEnd ("Fog End", Float) = 480
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 100

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature CITY_GLOW
            #pragma shader_feature CITY_CUTOUT
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex; float4 _MainTex_ST;
            half _Gray, _Contrast, _Ambient;
            float4 _LightDir;
            sampler2D _GlowMask;
            half4 _GlowColor;
            half _GlowBoost, _Glow, _Glow2, _Scatter, _Base, _AlbedoInGlow;
            float _CellSize;
            half _Cutoff;
            half4 _FogColor;
            float _FogStart, _FogEnd;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                half shade : TEXCOORD1;
                float2 wxz : TEXCOORD2;
            #if CITY_GLOW
                float3 wpos : TEXCOORD3;
                float3 wnrm : TEXCOORD4;
            #endif
            };

            v2f vert (appdata v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                v2f o;
                float3 wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 wnrm = UnityObjectToWorldNormal(v.normal);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                half ndl = saturate(dot(wnrm, normalize(_LightDir.xyz)));
                o.shade = _Ambient + (1 - _Ambient) * ndl;
                o.wxz = wpos.xz;
            #if CITY_GLOW
                o.wpos = wpos;
                o.wnrm = wnrm;
            #endif
                return o;
            }

            float hash31(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            half4 frag (v2f i) : SV_Target
            {
                half4 tex = tex2D(_MainTex, i.uv);
            #if CITY_CUTOUT
                clip(tex.a - _Cutoff);
            #endif
                half lum = dot(tex.rgb, half3(0.299, 0.587, 0.114));
                lum = saturate((lum - 0.5) * _Contrast + 0.5) * _Gray;
                half3 col = lum * i.shade;
                // Fog by horizontal distance from the square (works for the
                // orthographic top camera too): the city fades out at the edges.
                // Per pixel, because the ground is one big quad.
                half fog = saturate((length(i.wxz) - _FogStart) / max(_FogEnd - _FogStart, 1));

            #if CITY_GLOW
                // Push the sample point slightly inside the wall so each window
                // cell hashes the same across its whole face.
                // abs(y): the mirrored reflection lights the same windows.
                float3 hp = i.wpos - i.wnrm * 0.25;
                hp.y = abs(hp.y);
                float3 cell = floor(hp / _CellSize);
                // _Scatter 1: hits switch on a random share of windows.
                // _Scatter 0: everything fades together (street lamps).
                float h = hash31(cell) * _Scatter;
                half sharp = lerp(1, 12, _Scatter);
                half on = saturate((_Glow * 1.05 - h) * sharp);
                // Second track lights a different scatter of windows.
                half h2 = hash31(cell + 17.31) * _Scatter;
                on = max(on, saturate((_Glow2 * 1.05 - h2) * sharp));
                half always = step(h, _Base) * 0.35;
                half mask = tex2D(_GlowMask, i.uv).r;
                half lit = max(on, always) * mask;
                half3 glow = _GlowColor.rgb * _GlowBoost * lit * lerp(1, lum * 1.6 + 0.2, _AlbedoInGlow);
                col = col * (1 - lit * 0.6) + glow;
                fog *= 1 - lit * 0.5; // lit windows punch through the haze
            #endif

                col = lerp(col, _FogColor.rgb, fog);
                return half4(col, 1);
            }
            ENDCG
        }
    }
    // VertexLit supplies a ShadowCaster pass, so cameras can make a depth
    // texture (needed by the hologram contour effect).
    Fallback "Legacy Shaders/VertexLit"
}
