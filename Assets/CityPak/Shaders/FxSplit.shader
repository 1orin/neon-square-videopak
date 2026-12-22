// CityPak effect: chromatic split. Red and blue are pushed apart from the
// centre of the screen; _Kick punches the split wider on every kick.
Shader "CityPak/FxSplit"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Base ("Resting Split", Range(0, 0.02)) = 0.002
        _Punch ("Kick Split", Range(0, 0.08)) = 0.03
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
            half _Base, _Punch, _Kick;

            half4 frag (v2f_img i) : SV_Target
            {
                float2 d = (i.uv - 0.5) * (_Base + _Punch * _Kick) * 2;
                half4 c = tex2D(_MainTex, i.uv);
                c.r = tex2D(_MainTex, i.uv + d).r;
                c.b = tex2D(_MainTex, i.uv - d).b;
                return c;
            }
            ENDCG
        }
    }
    Fallback Off
}
