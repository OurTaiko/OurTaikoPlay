// A drum cabinet of world mode, all but its screen in one draw call: the light of the people in the hall
// (World Person's), the corners' shade baked into the mesh, and what lights up by itself.
//   COLOR      which drum part a corner is of: r 1P's skin, g 2P's, b 1P's rim, a 2P's
//   TEXCOORD1  x lamp, y the spare sticks in the bag, z how open to the hall's light
Shader "OurTaiko/World/Cabinet"
{
    Properties
    {
        [NoScaleOffset] _BaseMap ("Picture", 2D) = "white" {}
        [NoScaleOffset] _Mirror ("What Polish Shows", Cube) = "black" {}
        _Glow ("Struck: 1P's Skin, 2P's, 1P's Rim, 2P's", Vector) = (0,0,0,0)
        _Lamp ("Lamps", Color) = (0.6,0.6,0.6,1)
        _Sticks ("The Bag Holds 2P's Sticks", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Cabinet"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURECUBE(_Mirror); SAMPLER(sampler_Mirror);
            CBUFFER_START(UnityPerMaterial)
                half4 _Glow, _Lamp;
                float _Sticks;
            CBUFFER_END
            struct Attributes
            {
                float3 position : POSITION;
                half3 normal : NORMAL;
                half4 part : COLOR;
                float2 uv : TEXCOORD0;
                half3 extra : TEXCOORD1;
            };
            struct Varyings
            {
                float4 clip : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 world : TEXCOORD1;
                half4 normal : TEXCOORD2;
                half3 shine : TEXCOORD3;
            };
            Varyings Vertex(Attributes i)
            {
                Varyings o;
                o.world = TransformObjectToWorld(i.position);
                o.clip = i.extra.y > 0.5 && _Sticks < 0.5 ? float4(0, 0, 0, 0) : TransformWorldToHClip(o.world);
                o.uv = i.uv;
                o.normal = half4(TransformObjectToWorldNormal(i.normal), i.extra.z);
                o.shine = _Lamp.rgb * i.extra.x
                    + half3(1.0, 0.24, 0.08) * (_Glow.x * i.part.r + _Glow.y * i.part.g)
                    + half3(0.1, 0.55, 1.0) * (_Glow.z * i.part.b + _Glow.w * i.part.a);
                return o;
            }
            half4 Fragment(Varyings i) : SV_Target
            {
                half3 surface = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb;
                half3 normal = normalize(i.normal.xyz), view = normalize(GetWorldSpaceViewDir(i.world));
                Light sun = GetMainLight();
                half3 light = (SampleSH(normal) + sun.color * saturate(dot(normal, sun.direction) * 0.7h + 0.3h)) * i.normal.w;
                half glance = 1 - saturate(dot(view, normal));
                glance *= glance;
                half3 seen = SAMPLE_TEXTURECUBE_LOD(_Mirror, sampler_Mirror, reflect(-view, normal), 2.5).rgb;
                half3 color = surface * (light + i.shine) + i.shine * 0.12h + seen * i.normal.w * (0.05h + 0.3h * glance * glance);
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
