// The haze about the hall's lamps, added to the picture in one draw call: soft plates that either hang where
// they are (the sign, the lines of light) or turn to the eye (the lanterns).
//   COLOR      the light; a: its strength
//   TEXCOORD0  -1 to 1 over the plate
//   TEXCOORD1  how much of the plate, each way, is the lamp itself
//   TEXCOORD2  where the corner is from POSITION, in metres right and up of the eye
Shader "OurTaiko/World/Hall Glow"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend One One
        ZWrite Off
        Cull Off
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            struct Attributes { float3 position : POSITION; half4 color : COLOR; half2 uv : TEXCOORD0; half2 core : TEXCOORD1; float2 away : TEXCOORD2; };
            struct Varyings { float4 clip : SV_POSITION; half3 color : COLOR; half4 uv : TEXCOORD0; };
            Varyings Vertex(Attributes i)
            {
                Varyings o;
                float3 view = TransformWorldToView(TransformObjectToWorld(i.position));
                view.xy += i.away;
                // A little towards the eye, so that the lamp does not cut its own haze.
                if (any(i.away)) view *= 1 - 0.2 / max(1, length(view));
                o.clip = TransformWViewToHClip(view);
                o.color = half3(SRGBToLinear(i.color.rgb)) * i.color.a;
                o.uv = half4(i.uv, i.core);
                return o;
            }
            half4 Fragment(Varyings i) : SV_Target
            {
                half2 off = max(abs(i.uv.xy) - i.uv.zw, 0) / (1 - i.uv.zw);
                half left = saturate(1 - length(off));
                return half4(i.color * left * left, 0);
            }
            ENDHLSL
        }
    }
}
