Shader "OurTaiko/RPG Folder"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _Target ("Category colour", Vector) = (0.557,0.831,0.118,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "CanUseSpriteAtlas"="True" }
        Cull Off Lighting Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata { float4 vertex:POSITION; float2 uv:TEXCOORD0; fixed4 color:COLOR; };
            struct v2f { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; fixed4 color:COLOR; };
            sampler2D _MainTex;
            float4 _Target;
            v2f vert(appdata v) { v2f o; o.vertex=UnityObjectToClipPos(v.vertex); o.uv=v.uv; o.color=v.color; return o; }
            float3 hsv(float3 c)
            {
                float4 k=float4(0,-1.0/3.0,2.0/3.0,-1);
                float4 p=lerp(float4(c.bg,k.wz),float4(c.gb,k.xy),step(c.b,c.g));
                float4 q=lerp(float4(p.xyw,c.r),float4(c.r,p.yzx),step(p.x,c.r));
                float d=q.x-min(q.w,q.y);
                return float3(abs(q.z+(q.w-q.y)/(6*d+1e-10)),d/(q.x+1e-10),q.x);
            }
            fixed4 frag(v2f i):SV_Target
            {
                float4 pixel=tex2D(_MainTex,i.uv);
                #ifndef UNITY_COLORSPACE_GAMMA
                pixel.rgb=LinearToGammaSpace(pixel.rgb);
                #endif
                float3 source=hsv(float3(142,212,30)/255);
                float3 target=hsv(_Target.rgb);
                float3 value=hsv(pixel.rgb);
                value.x=frac(value.x+target.x-source.x);
                value.yz=saturate(value.yz*target.yz/source.yz);
                float3 p=abs(frac(value.xxx+float3(1,2.0/3.0,1.0/3.0))*6-3);
                pixel.rgb=value.z*lerp(float3(1,1,1),saturate(p-1),value.y);
                #ifndef UNITY_COLORSPACE_GAMMA
                pixel.rgb=GammaToLinearSpace(pixel.rgb);
                #endif
                return pixel*i.color;
            }
            ENDCG
        }
    }
}
