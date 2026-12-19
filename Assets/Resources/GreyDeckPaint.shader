Shader "UavUsv/GreyDeckPaint"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Standard noforwardadd exclude_path:deferred
        #include "UnityCG.cginc"

        struct Input
        {
            fixed4 paint : COLOR;
            float3 worldPos;
            float3 worldNormal;
        };

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            half3 colour = IN.paint.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
                colour = GammaToLinearSpace(colour);
            #endif
            half lamp = step(.8h, IN.paint.a);
            half glass = step(.3h, IN.paint.a) - lamp;
            half3 view = normalize(UnityWorldSpaceViewDir(IN.worldPos));
            half grazing = 1.0h - saturate(dot(view, normalize(IN.worldNormal)));
            half rim = grazing * grazing * grazing;
            o.Albedo = colour;
            o.Metallic = .18h + glass * .16h;
            o.Smoothness = .38h + glass * .44h;
            // Reflected sky comes from Standard's existing scene probe. Only
            // a small cool fill reaches the grazing edges of the painted rail.
            o.Emission = colour * .14h + half3(.029h,.045h,.059h) * rim;
            o.Emission += glass * half3(.009h,.014h,.018h) * (.45h + .55h * view.y);
            half pulse = .5h + .5h * sin(_Time.y * 3.35);
            o.Emission += lamp * half3(1.0h,.055h,.04h) * (.20h + 2.8h * pulse * pulse);
            o.Alpha = 1.0h;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
