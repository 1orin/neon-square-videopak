// CityPak effect: dreamy soft focus. A cheap 9-tap blur mixed back over the
// image with a gentle lift in the shadows. Used together with Kino Bloom.
Shader "CityPak/FxDream"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Spread ("Blur Spread (pixels)", Range(0, 12)) = 5
        _Mix ("Blur Mix", Range(0, 1)) = 0.6
        _Lift ("Haze Lift", Range(0, 0.5)) = 0.12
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
            half _Spread, _Mix, _Lift;

            half4 frag (v2f_img i) : SV_Target
            {
                float2 o = _MainTex_TexelSize.xy * _Spread;
                half4 c = tex2D(_MainTex, i.uv);
                half3 b = c.rgb * 0.2;
                b += tex2D(_MainTex, i.uv + float2( o.x, 0)).rgb * 0.1;
                b += tex2D(_MainTex, i.uv + float2(-o.x, 0)).rgb * 0.1;
                b += tex2D(_MainTex, i.uv + float2(0,  o.y)).rgb * 0.1;
                b += tex2D(_MainTex, i.uv + float2(0, -o.y)).rgb * 0.1;
                b += tex2D(_MainTex, i.uv + o * 1.4).rgb * 0.1;
                b += tex2D(_MainTex, i.uv - o * 1.4).rgb * 0.1;
                b += tex2D(_MainTex, i.uv + float2(o.x, -o.y) * 1.4).rgb * 0.1;
                b += tex2D(_MainTex, i.uv + float2(-o.x, o.y) * 1.4).rgb * 0.1;
                half3 col = lerp(c.rgb, b, _Mix);
                col = col + b * _Lift + _Lift * 0.25; // soft haze
                return half4(col, c.a);
            }
            ENDCG
        }
    }
    Fallback Off
}
