// The round shadow under a person of the world mode: darkest in the middle, nothing at its edge.
Shader "OurTaiko/World Person Shadow"
{
    Properties { _Darkness ("Darkness", Range(0,1)) = 0.5 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-100" "IgnoreProjector"="True" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            ZWrite Off
            Offset -1, -1
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half _Darkness;
            CBUFFER_END
            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vertex(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv * 2 - 1;
                return output;
            }
            half4 Fragment(Varyings input) : SV_Target
            {
                half near = saturate(1 - dot(input.uv, input.uv));
                return half4(0, 0, 0, near * near * _Darkness);
            }
            ENDHLSL
        }
    }
}
