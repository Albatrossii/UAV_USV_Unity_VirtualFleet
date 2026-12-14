Shader "UavUsv/M3PositionLights"
{
    Properties
    {
        _Strip ("Cyan strip", Color) = (.235, .965, .937, 1)
        _Light ("Position light", Color) = (.106, .973, .992, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+100" "IgnoreProjector" = "True" }
        Pass
        {
            // Opaque inlays and additive flares share a pass. Depth testing
            // keeps light on the far side of the body from shining through.
            Blend One OneMinusSrcAlpha
            Cull Off
            ZWrite Off
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            half4 _Strip, _Light;
            struct Output
            {
                float4 pos : SV_POSITION;
                half3 halo : TEXCOORD0;
            };

            Output vert(appdata_base v)
            {
                Output o;
                float2 corner = v.texcoord.xy;
                float4 center = UnityObjectToClipPos(v.vertex);
                // At normal viewing distances the core is about two pixels
                // across. At close range its size follows the physical lamp.
                float minRadius = clamp(.011 * _ScreenParams.y, 4.5, 8.0);
                float radius = max(.0805 * UNITY_MATRIX_P._m11, minRadius * 2.0 * center.w / _ScreenParams.y);
                center.xy += corner * radius * float2(_ScreenParams.y / _ScreenParams.x, 1.0);
                o.pos = center;
                o.halo = half3(corner, abs(corner.x));
                return o;
            }

            half4 frag(Output i) : SV_Target
            {
                if (i.halo.z < .5h) return half4(_Strip.rgb, 1.0h);
                half r2 = dot(i.halo.xy, i.halo.xy);
                half glow = .17h * exp(-6.5h * r2) + .48h * exp(-27.0h * r2);
                half core = 1.0h - smoothstep(.004h, .031h, r2);
                half white = .42h * (1.0h - smoothstep(0.0h, .013h, r2));
                return half4(_Light.rgb * (glow + .94h * core) + white, 0.0h);
            }
            ENDCG
        }
    }
}
