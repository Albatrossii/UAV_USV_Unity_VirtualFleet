Shader "UavUsv/PrototypeBRotorBlur"
{
    Properties
    {
        _Opacity ("Opacity", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            half _Opacity;

            struct FragmentInput
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_FOG_COORDS(1)
            };

            FragmentInput vert(appdata_base input)
            {
                FragmentInput output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.uv = input.texcoord.xy * 2.0 - 1.0;
                UNITY_TRANSFER_FOG(output, output.position);
                return output;
            }

            fixed4 frag(FragmentInput input) : SV_Target
            {
                float radius = length(input.uv);
                float bladeSweep = smoothstep(.23, .52, radius) *
                    (1.0 - smoothstep(.72, 1.0, radius));
                float2 direction = input.uv / max(.001, radius);
                float arcs = smoothstep(.34, .92, abs(dot(direction, float2(.82, .57))));
                fixed4 color = fixed4(.18, .22, .24, bladeSweep * (.11 + .32 * arcs) * _Opacity);
                UNITY_APPLY_FOG(input.fogCoord, color);
                return color;
            }
            ENDCG
        }
    }
}
