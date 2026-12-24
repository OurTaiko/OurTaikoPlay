// The hall of world mode: one picture atlas under one baked light picture, in one draw call. Nothing is lit while
// the game runs. What shines says so in its vertices, and what is polished shows the hall itself, from one small
// cube picture taken in its middle and laid on the hall's box.
//   COLOR      tint; a: how far the surface shines by itself (0 lit, 1 its own light only)
//   TEXCOORD2  x polish, y the shine's place in the slow running of the lamps (0: it is steady)
Shader "OurTaiko/World/Hall"
{
    Properties
    {
        [NoScaleOffset] _Atlas ("Pictures", 2D) = "white" {}
        [NoScaleOffset] _Light ("Baked Light (square root, 4 at white)", 2D) = "gray" {}
        [NoScaleOffset] _Mirror ("What Polish Shows", Cube) = "black" {}
        _MirrorAt ("Where It Was Taken", Vector) = (0,1.4,0,0)
        _MirrorMin ("The Hall's Box: Least", Vector) = (-9,0,-6,0)
        _MirrorMax ("The Hall's Box: Most", Vector) = (9,4,6,0)
        [HideInInspector] _BakeShine ("Light Given Off While Baking", Float) = 5
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        TEXTURE2D(_Atlas); SAMPLER(sampler_Atlas);
        TEXTURE2D(_Light); SAMPLER(sampler_Light);
        TEXTURECUBE(_Mirror); SAMPLER(sampler_Mirror);
        CBUFFER_START(UnityPerMaterial)
            float4 _MirrorAt, _MirrorMin, _MirrorMax;
            float _BakeShine;
        CBUFFER_END
        struct Attributes
        {
            float3 position : POSITION;
            half3 normal : NORMAL;
            half4 color : COLOR;
            float2 uv : TEXCOORD0;
            float2 light : TEXCOORD1;
            half2 finish : TEXCOORD2;
        };
        ENDHLSL
        Pass
        {
            Name "Hall"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            struct Varyings
            {
                float4 clip : SV_POSITION;
                float4 uv : TEXCOORD0;
                float3 world : TEXCOORD1;
                half3 normal : TEXCOORD2;
                half4 color : COLOR;
                half2 finish : TEXCOORD3;
            };
            Varyings Vertex(Attributes i)
            {
                Varyings o;
                o.world = TransformObjectToWorld(i.position);
                o.clip = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(i.normal);
                o.uv = float4(i.uv, i.light);
                o.color = half4(SRGBToLinear(i.color.rgb), i.color.a);
                o.finish = half2(i.finish.x, i.finish.y > 0 ? 0.72 + 0.28 * sin(_Time.y * 1.7 - i.finish.y * 40) : 1);
                return o;
            }
            half4 Fragment(Varyings i) : SV_Target
            {
                half3 surface = SAMPLE_TEXTURE2D(_Atlas, sampler_Atlas, i.uv.xy).rgb * i.color.rgb;
                half3 light = SAMPLE_TEXTURE2D(_Light, sampler_Light, i.uv.zw).rgb;
                half3 color = surface * lerp(light * light * 4, i.finish.yyy * 1.35, i.color.a);
                if (i.finish.x > 0.01)
                {
                    half3 view = normalize(GetWorldSpaceViewDir(i.world)), normal = normalize(i.normal);
                    float3 way = reflect(-view, normal);
                    float3 far = max((_MirrorMax.xyz - i.world) / way, (_MirrorMin.xyz - i.world) / way);
                    float reach = min(min(far.x, far.y), far.z);
                    half3 seen = SAMPLE_TEXTURECUBE_LOD(_Mirror, sampler_Mirror, i.world + way * reach - _MirrorAt.xyz, saturate(reach * 0.35) * 2).rgb;
                    half glance = 1 - saturate(dot(view, normal));
                    glance *= glance; glance *= glance;
                    color += seen * i.finish.x * (0.12 + 0.75 * glance);
                }
                return half4(color, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "Meta"
            Tags { "LightMode"="Meta" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/MetaInput.hlsl"
            struct Varyings { float4 clip : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
            Varyings Vertex(Attributes i)
            {
                Varyings o;
                o.clip = MetaVertexPosition(float4(i.position, 1), i.light, i.light, unity_LightmapST, unity_DynamicLightmapST);
                o.uv = i.uv;
                o.color = half4(SRGBToLinear(i.color.rgb), i.color.a);
                return o;
            }
            half4 Fragment(Varyings i) : SV_Target
            {
                half3 surface = SAMPLE_TEXTURE2D(_Atlas, sampler_Atlas, i.uv).rgb * i.color.rgb;
                MetaInput meta = (MetaInput)0;
                meta.Albedo = surface * (1 - i.color.a);
                meta.Emission = surface * i.color.a * _BakeShine;
                return MetaFragment(meta);
            }
            ENDHLSL
        }
    }
}
