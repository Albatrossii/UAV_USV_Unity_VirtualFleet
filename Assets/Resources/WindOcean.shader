Shader "UavUsv/WindOcean"
{
    Properties
    {
        _DeepColor ("Deep Water (sRGB)", Vector) = (0.094, 0.151, 0.181, 1)
        _ShallowColor ("Wave Faces (sRGB)", Vector) = (0.150, 0.216, 0.253, 1)
        _HorizonColor ("Reflected Horizon (sRGB)", Vector) = (0.35, 0.42, 0.46, 1)
        _ZenithColor ("Reflected Sky (sRGB)", Vector) = (0.21, 0.30, 0.35, 1)
        _WindDirection ("Wind Direction XZ", Vector) = (0.88, 0, 0.48, 0)
        _WindSpeed ("Wind Speed", Range(0, 20)) = 6.5
        _WaveAmplitude ("Wave Amplitude", Range(0, 1.5)) = 0.23
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            float4 _DeepColor;
            float4 _ShallowColor;
            float4 _HorizonColor;
            float4 _ZenithColor;
            float4 _WindDirection;
            float _WindSpeed;
            float _WaveAmplitude;

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 worldPosition : TEXCOORD0;
                float waveHeight : TEXCOORD1;
                UNITY_FOG_COORDS(2)
            };

            float2 WindCoordinates(float2 position)
            {
                float2 wind = normalize(_WindDirection.xz + float2(0.0001, 0.0));
                return float2(dot(position, wind), dot(position, float2(-wind.y, wind.x)));
            }

            float Wave(float distance, float wavelength, float phase)
            {
                return sin(distance * (6.2831853 / wavelength) + phase);
            }

            float Height(float2 p)
            {
                float t = _Time.y * lerp(0.45, 1.05, saturate(_WindSpeed / 15.0));
                float height = 0.42 * Wave(p.x, 95.0, 0.28 * t)
                    + 0.30 * Wave(dot(p, float2(cos(0.62), sin(0.62))), 58.0, 0.40 * t + 1.3)
                    + 0.18 * Wave(dot(p, float2(cos(-0.95), sin(-0.95))), 34.0, 0.55 * t + 2.5)
                    + 0.10 * Wave(dot(p, float2(cos(1.35), sin(1.35))), 21.0, 0.72 * t + 0.8);
                return height * _WaveAmplitude;
            }

            Varyings vert(float4 vertex : POSITION)
            {
                Varyings output;
                output.worldPosition = mul(unity_ObjectToWorld, vertex).xyz;
                output.waveHeight = Height(WindCoordinates(output.worldPosition.xz));
                output.worldPosition.y += output.waveHeight;
                output.position = UnityWorldToClipPos(output.worldPosition);
                UNITY_TRANSFER_FOG(output, output.position);
                return output;
            }

            float2 FilteredWave(float phase)
            {
                float pixelSpan = fwidth(phase);
                return float2(sin(phase), cos(phase)) / (1.0 + 1.5 * pixelSpan * pixelSpan);
            }

            float WaveCell(float2 cell)
            {
                float3 hash = frac(cell.xyx * 0.1031);
                hash += dot(hash, hash.yzx + 33.33);
                return frac((hash.x + hash.y) * hash.z);
            }

            float WaveNoise(float2 position)
            {
                float2 cell = floor(position);
                float2 fraction = frac(position);
                fraction = fraction * fraction * (3.0 - 2.0 * fraction);
                return lerp(
                    lerp(WaveCell(cell), WaveCell(cell + float2(1.0, 0.0)), fraction.x),
                    lerp(WaveCell(cell + float2(0.0, 1.0)), WaveCell(cell + 1.0), fraction.x),
                    fraction.y
                );
            }

            half4 frag(Varyings input) : SV_Target
            {
                float t = _Time.y * lerp(0.50, 1.15, saturate(_WindSpeed / 15.0));
                float2 p = WindCoordinates(input.worldPosition.xz);
                // Slowly moving wave groups vary the spacing, direction and
                // strength of crests across the water, as in the B preview.
                float packet = WaveNoise(p * float2(0.043, 0.095) - float2(0.028, 0.009) * t);
                float eddy = WaveNoise(p.yx * float2(0.137, 0.066) + float2(4.9, 2.6) - float2(0.012, 0.031) * t);
                float drift = (packet - 0.5) * 8.6;
                float crosswind = (eddy - 0.5) * 7.2;
                float swellPhase = dot(p, float2(0.31, 0.088)) - t * 0.66 + drift + 0.22 * crosswind;
                float chopPhase = dot(p, float2(0.56, -0.21)) - t * 1.18 + crosswind - 0.24 * drift;
                float2 swell = FilteredWave(swellPhase) * lerp(0.50, 1.0, eddy);
                float2 chop = FilteredWave(chopPhase) * lerp(0.27, 0.82, packet);
                float3 eye = UnityWorldSpaceViewDir(input.worldPosition);
                float eyeDistance = max(length(eye), 0.001);
                float rippleWeight = 1.0 - smoothstep(9.0, 34.0, eyeDistance);
                float2 ripples = FilteredWave(dot(p, float2(5.2, 1.16)) - t * 2.35 + drift + crosswind)
                    * rippleWeight;
                float2 crossRipples = FilteredWave(dot(p, float2(10.1, -4.8)) - t * 3.5 + crosswind - 0.7 * drift)
                    * rippleWeight * lerp(0.30, 0.92, eddy);

                float2 slope = swell.y * float2(0.077, 0.019)
                    + chop.y * float2(0.047, -0.022)
                    + ripples.y * float2(0.039, 0.013)
                    + crossRipples.y * float2(0.027, -0.013);
                float2 wind = normalize(_WindDirection.xz + float2(0.0001, 0.0));
                float2 worldSlope = wind * slope.x + float2(-wind.y, wind.x) * slope.y;
                float3 normal = normalize(float3(-worldSlope.x, 1.0, -worldSlope.y));
                float3 view = eye / eyeDistance;
                float3 reflected = reflect(-view, normal);

                float glancing = 1.0 - saturate(dot(normal, view));
                float fresnel = 0.045 + 0.43 * pow(glancing, 3.6);
                float3 sky = lerp(_HorizonColor.rgb, _ZenithColor.rgb,
                                  smoothstep(0.02, 0.72, reflected.y));
                float waterTone = saturate(0.50 + input.waveHeight * 0.28 + (packet - 0.5) * 0.10
                    + swell.x * 0.14 + chop.x * 0.06 + ripples.x * 0.06 + crossRipples.x * 0.025);
                float3 water = lerp(_DeepColor.rgb, _ShallowColor.rgb, waterTone);
                float3 sun = normalize(UnityWorldSpaceLightDir(input.worldPosition));
                float sunAlignment = saturate(dot(reflected, sun));
                float glint = pow(sunAlignment, 15.0) * 0.041 + pow(sunAlignment, 54.0) * 0.021;
                float3 color = lerp(water, sky, fresnel) + float3(0.78, 0.90, 0.96) * glint;
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    color = GammaToLinearSpace(color);
                #endif
                half4 output = half4(color, 1.0);
                UNITY_APPLY_FOG(input.fogCoord, output);
                return output;
            }
            ENDCG
        }
    }
}
