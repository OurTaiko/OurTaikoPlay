// A plate of frosted glass on a canvas (OurTaiko.GlassBackdrop): the blurred picture of what is
// behind it, read at each vertex's place on the screen (the second UV set, which GlassBackdrop
// writes), washed with _Tint by the tint's alpha. The sprite's alpha is the plate's shape and the
// graphic's alpha its opacity. With _Glass 0 there is no picture: the plate is the tint alone, at
// _PlainAlpha.
Shader "OurTaiko/Glass"
{
    Properties
    {
        [PerRendererData] _MainTex ("Shape", 2D) = "white" {}
        _GlassTex ("Blurred screen", 2D) = "black" {}
        _Tint ("Tint (alpha: how much)", Color) = (1,1,1,0.5)
        _Glass ("Has the blurred screen", Float) = 0
        _PlainAlpha ("Opacity without it", Float) = 0.9
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass
        {
            CGPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _GlassTex;
            fixed4 _Tint;
            float _Glass;
            float _PlainAlpha;

            struct Attributes
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 screen : TEXCOORD1;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 screen : TEXCOORD1;
            };

            Varyings Vertex(Attributes input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.color = input.color;
                output.uv = input.uv;
                output.screen = input.screen;
                return output;
            }

            fixed4 Fragment(Varyings input) : SV_Target
            {
                fixed shape = tex2D(_MainTex, input.uv).a;
                fixed3 behind = tex2D(_GlassTex, input.screen).rgb;
                fixed3 colour = lerp(_Tint.rgb, lerp(behind, _Tint.rgb, _Tint.a), _Glass);
                return fixed4(colour, shape * input.color.a * lerp(_PlainAlpha, 1, _Glass));
            }
            ENDCG
        }
    }
}
