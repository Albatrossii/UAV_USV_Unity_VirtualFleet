Shader "UavUsv/BowFoam"
{
    Properties { _Strength ("Foam", Range(0,1)) = 0 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off
        Offset -1, -1
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float _Strength;
            struct Varyings { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float2 p : TEXCOORD1; };
            Varyings vert(appdata_base v)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                o.p = mul(unity_ObjectToWorld, v.vertex).xz;
                return o;
            }
            float hash(float2 p)
            {
                float3 q = frac(p.xyx * float3(.1031,.1030,.0973));
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }
            float noise(float2 p)
            {
                float2 i = floor(p), t = frac(p);
                t = t * t * (3 - 2 * t);
                return lerp(lerp(hash(i),hash(i + float2(1,0)),t.x),
                            lerp(hash(i + float2(0,1)),hash(i+1),t.x),t.y);
            }
            half4 frag(Varyings i) : SV_Target
            {
                float u = i.uv.x, v = i.uv.y;
                float bubbles = noise(i.p * 14.0 + _Time.y * float2(.6,-.5));
                float grain = noise(i.p * 58.0 - _Time.y * .75);
                grain = lerp(grain, .5, saturate(length(fwidth(i.p)) * 19.0));
                float bow = 1.0 - smoothstep(.10,.48,u);
                float patch = bubbles * .65 + grain * .35;
                float edge = smoothstep(.0,.19,v) * (1.0 - smoothstep(.32, .98, v + .38 * (.55 - patch)));
                float foam = smoothstep(.32, .68, patch + .11 * bow - .22 * v);
                float fade = smoothstep(0,.061,u) * (1.0 - smoothstep(.48,1.0,u));
                return half4(.70,.80,.85, _Strength * fade * edge * (.17 + .83 * foam) * (.48 + .51 * bow));
            }
            ENDCG
        }
    }
}
