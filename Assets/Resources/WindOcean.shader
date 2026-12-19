Shader "UavUsv/WindOcean"
{
    Properties
    {
        // B preset: #1a394e, #406479, #b4c5d4, #52799e in linear RGB.
        _DeepColor ("Deep Water (linear)", Vector) = (0.01033, 0.04092, 0.07619, 1)
        _ShallowColor ("Wave Faces (linear)", Vector) = (0.05127, 0.12744, 0.19120, 1)
        _HorizonColor ("Reflected Horizon (linear)", Vector) = (0.45641, 0.55834, 0.65837, 1)
        _ZenithColor ("Reflected Sky (linear)", Vector) = (0.08438, 0.19120, 0.34191, 1)
        [HideInInspector] _WaveNoise ("Wave Noise", 2D) = "gray" {}
        [HideInInspector] _WaveSlopes ("Wind wave slopes", 2D) = "gray" {}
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
            sampler2D _WaveNoise;
            sampler2D _WaveSlopes;
            float4 _WaveNoise_TexelSize;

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

            // Derivative filtering fades waves too small to resolve on this pixel.
            float4 BandLimit(float4 phase)
            {
                float4 span = fwidth(phase);
                return rcp(1.0 + 1.5 * span * span);
            }

            float4 SmoothNoise(float2 p)
            {
                float2 f = frac(p);
                float2 uv = floor(p) + f * f * (3.0 - 2.0 * f);
                return tex2D(_WaveNoise, (uv + 0.5) * _WaveNoise_TexelSize.xy);
            }

            half4 frag(Varyings input) : SV_Target
            {
                float t = _Time.y * lerp(0.675, 1.425, saturate(_WindSpeed / 15.0));
                float2 p = WindCoordinates(input.worldPosition.xz);
                float3 eye = UnityWorldSpaceViewDir(input.worldPosition);
                float eyeDistance = max(length(eye), 0.001);
                float3 view = eye / eyeDistance;

                // Keep the original displaced mesh and CPU wake samples in sync.
                // The preview's shorter swells live below the large map's mesh spacing.
                float4 packet = SmoothNoise(p * float2(0.17, 0.24) - float2(0.045, 0.017) * t);
                float4 drift = SmoothNoise(p * float2(0.53, 0.84) + float2(t * 0.07, 4.6));
                float4 eddy = SmoothNoise(p.yx * float2(0.78, 0.53) + float2(2.1, -t * 0.06));
                float4 kx = float4(0.83, 0.43, 0.55, 2.79);
                float4 kz = float4(0.04, 1.26, -2.25, -1.93);
                float4 phase = p.x * kx + p.y * kz - t * float4(1.20, 1.54, 2.06, 2.32)
                             + (packet - 0.5) * float4(2.7, 3.1, 4.6, 5.7)
                             + (drift - 0.5) * float4(0.32, 0.48, 0.77, 1.20);
                float4 amp = float4(0.060, 0.038, 0.023, 0.012) * 0.72
                           * (0.64 + 0.72 * packet.zwxy) * BandLimit(phase);
                float4 elevation, gradient;
                sincos(phase, elevation, gradient);
                float swell = dot(elevation, amp);
                float2 slope = float2(dot(gradient * amp, kx), dot(gradient * amp, kz));

                // Short chop bridges the gap between the swells and the three
                // progressively finer, non-uniform ripples in the B preview.
                float detail = 1.0 - smoothstep(18.0, 110.0, eyeDistance);
                float2 q = p + (packet.rg - .5) * 1.26 + (drift.rb - .5) * .31;
                float3 chop = tex2D(_WaveSlopes, q * .039 - float2(.027,.003) * t).rgb - .5;
                float2 crossWind = float2(.79 * q.x + .61 * q.y, -.61 * q.x + .79 * q.y);
                float3 crossSea = tex2D(_WaveSlopes, crossWind * .109 - float2(.054,.006) * t).rgb - .5;
                float2 fine = tex2D(_WaveSlopes, (q + .09 * eddy.gb) * .265 - float2(.071,-.014) * t).rg - .5;
                slope = slope * .77 + .29 * chop.xy;
                slope += detail * (.29 * float2(.79 * crossSea.x - .61 * crossSea.y,
                                                 .61 * crossSea.x + .79 * crossSea.y)
                                   + .27 * fine) * (.63 + .74 * eddy.a);
                float2 wind = normalize(_WindDirection.xz + float2(0.0001, 0.0));
                float2 worldSlope = wind * slope.x + float2(-wind.y, wind.x) * slope.y;
                float3 normal = normalize(float3(-worldSlope.x, 1.0, -worldSlope.y));
                float3 reflected = reflect(-view, normal);
                float glancing = 1.0 - saturate(dot(normal, view));
                float g2 = glancing * glancing;
                float fresnel = (0.061 + .68 * g2 * g2 * glancing) * .80;

                // Sky gradient and soft cloud reflections in linear light. No
                // reflection camera, render texture or additional scene pass.
                float skyHeight = saturate(reflected.y);
                float3 sky = lerp(_HorizonColor.rgb, _ZenithColor.rgb, pow(skyHeight, 0.58));
                float2 layer = reflected.xz * float2(1.8, 3.1) / (0.22 + skyHeight);
                float cloud = SmoothNoise(layer + float2(t * 0.012, 0.0)).b;
                float cloudMask = smoothstep(0.48, 0.86, cloud) * smoothstep(0.015, 0.24, skyHeight);
                sky = lerp(sky, float3(0.799, 0.823, 0.831), 0.27 * cloudMask);
                float waterTone = 0.29 + 1.50 * swell + 0.19 * eddy.b
                                + input.waveHeight * 0.33 + .30 * chop.z + .14 * crossSea.z;
                float3 water = lerp(_DeepColor.rgb, _ShallowColor.rgb, clamp(waterTone, 0.04, 0.91));
                float3 color = lerp(water, sky, fresnel);

                // Mip-filtered grain breaks up both whitecaps and sun glints.
                float2 uv = (p * float2(9.2, 17.8) - float2(0.33, 0.13) * t) * _WaveNoise_TexelSize.xy;
                float foam = tex2D(_WaveNoise, uv).r;
                float grain = tex2D(_WaveNoise, (p * 28.4 - float2(0.37, 0.41) * t) * _WaveNoise_TexelSize.xy).g;
                float3 sun = normalize(UnityWorldSpaceLightDir(input.worldPosition));
                float aligned = saturate(dot(reflected, sun));
                float shine = pow(aligned, 71.0);
                float spark = smoothstep(0.50, 0.84, grain) * detail;
                float glint = 0.27 * shine + (0.69 + 0.18 * spark) * shine * shine * shine * shine;
                color += float3(1.0, 0.896, 0.687) * (0.37 * glint * (0.40 + 0.60 * glancing));
                float breakup = smoothstep(0.56, 0.86, 0.68 * foam + 0.32 * grain);
                float crest = smoothstep(0.061, 0.122, swell + chop.z * .095 + (foam - 0.5) * 0.028);
                color = lerp(color, float3(0.70, 0.83, 0.85), crest * breakup * 0.13 * detail);

                // The map is much larger than the HTML stage. Keep haze off
                // the formation, then merge with Unity's existing distant fog.
                float haze = 1.0 - exp(-max(eyeDistance - 32.0, 0.0) * 0.0014);
                color = lerp(color, _HorizonColor.rgb, haze * 0.72);
                #if defined(UNITY_COLORSPACE_GAMMA)
                    color = LinearToGammaSpace(color);
                #endif
                half4 output = half4(color, 1.0);
                UNITY_APPLY_FOG(input.fogCoord, output);
                return output;
            }
            ENDCG
        }
    }
}
