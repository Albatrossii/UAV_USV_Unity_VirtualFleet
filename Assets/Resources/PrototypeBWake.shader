Shader "UavUsv/PrototypeBWake"
{
    Properties
    {
        _Color ("Foam", Color) = (0.54, 0.64, 0.69, 0.44)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off
        Offset -1, -1
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma target 3.0
            #include "UnityCG.cginc"

            fixed4 _Color;

            struct VertexInput
            {
                float4 vertex : POSITION;
                float3 uv : TEXCOORD0;
                half4 color : COLOR;
            };
            struct FragmentInput
            {
                float4 position : SV_POSITION;
                float3 uv : TEXCOORD0;
                float2 world : TEXCOORD1;
                half4 color : COLOR;
                UNITY_FOG_COORDS(2)
            };

            FragmentInput vert(VertexInput input)
            {
                FragmentInput output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.world = mul(unity_ObjectToWorld, input.vertex).xz;
                output.uv = input.uv;
                output.color = input.color;
                UNITY_TRANSFER_FOG(output, output.position);
                return output;
            }

            float Hash(float2 value)
            {
                return frac(sin(dot(value, float2(127.1, 311.7))) * 43758.5453);
            }

            float Noise(float2 samplePosition)
            {
                float2 cell = floor(samplePosition);
                float2 f = frac(samplePosition);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(cell), Hash(cell + float2(1, 0)), f.x),
                    lerp(Hash(cell + float2(0, 1)), Hash(cell + 1), f.x), f.y);
            }

            fixed4 frag(FragmentInput input) : SV_Target
            {
                float along = input.uv.y;
                float diffusion = saturate(input.uv.z);
                float patches = Noise(input.world * 3.1 + float2(1.4, 8.2));
                float across = abs(input.uv.x + .15 * (patches - .5));
                float expansion = smoothstep(.03, .82, along);
                float wingCenter = lerp(.60, .72, expansion);
                float wingWidth = lerp(.28, .37, expansion);
                float wing = 1.0 - smoothstep(.01, wingWidth, abs(across - wingCenter));
                float churn = (1.0 - smoothstep(.08, .64, across)) *
                    (1.0 - smoothstep(.08, .53, along)) * .62;
                float2 grainPoint = input.world * 15.0 + _Time.y * float2(.13, -.09);
                float grain = Noise(grainPoint);
                float grainWeight = 1.0 - smoothstep(.28, 1.05, length(fwidth(grainPoint)));
                float foamDetail = lerp(.5, grain, grainWeight) * .48 + patches * .52;
                float foam = smoothstep(lerp(.29, .50, expansion) + .11 * diffusion, .77, foamDetail);
                float edge = 1.0 - smoothstep(lerp(.74, .61, diffusion), .98, across);
                float foundation = wing * lerp(.36, .05, expansion) * lerp(1.0, .35, diffusion);
                float coverage = (foundation + (wing * .57 + churn) * foam) * edge;
                half4 color = half4(_Color.rgb * (.81 + .19 * foam), saturate(coverage) * input.color.a * _Color.a);
                UNITY_APPLY_FOG(input.fogCoord, color);
                return color;
            }
            ENDCG
        }
    }
}
