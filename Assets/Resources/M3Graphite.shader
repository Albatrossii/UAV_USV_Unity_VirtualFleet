Shader "UavUsv/M3Graphite"
{
    Properties
    {
        _Color ("Graphite", Color) = (.166, .224, .255, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Standard noforwardadd exclude_path:deferred
        #include "UnityCG.cginc"

        half4 _Color;
        struct Input
        {
            float3 worldPos;
            float3 worldNormal;
        };

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            half3 view = normalize(UnityWorldSpaceViewDir(IN.worldPos));
            half grazing = 1.0h - saturate(dot(view, normalize(IN.worldNormal)));
            o.Albedo = _Color.rgb;
            o.Metallic = .20h;
            o.Smoothness = .46h;
            o.Emission = .12h * _Color.rgb + half3(.035h, .063h, .075h) * grazing * grazing * grazing;
            o.Alpha = 1.0h;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
