// Blurs a picture of the screen for the frosted glass (OurTaiko.GlassBackdrop): the dual filter,
// one pass that halves the picture and one that doubles it, run a few times each way by
// Graphics.Blit. Neither pass blends; the source is taken as it is.
Shader "Hidden/OurTaiko/Glass Blur"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
    }
    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        float4 _MainTex_TexelSize;

        struct Varyings
        {
            float4 position : SV_POSITION;
            float2 uv : TEXCOORD0;
        };

        Varyings Vertex(appdata_img input)
        {
            Varyings output;
            output.position = UnityObjectToClipPos(input.vertex);
            output.uv = input.texcoord;
            return output;
        }

        // Half the size: the middle four times and the four corners of the pixel it covers.
        fixed4 Down(Varyings input) : SV_Target
        {
            float2 offset = _MainTex_TexelSize.xy * 0.5;
            fixed4 sum = tex2D(_MainTex, input.uv) * 4;
            sum += tex2D(_MainTex, input.uv - offset);
            sum += tex2D(_MainTex, input.uv + offset);
            sum += tex2D(_MainTex, input.uv + float2(offset.x, -offset.y));
            sum += tex2D(_MainTex, input.uv - float2(offset.x, -offset.y));
            return sum / 8;
        }

        // Twice the size: a ring of eight around the pixel, the diagonal ones twice.
        fixed4 Up(Varyings input) : SV_Target
        {
            float2 offset = _MainTex_TexelSize.xy * 0.5;
            fixed4 sum = tex2D(_MainTex, input.uv + float2(-offset.x * 2, 0));
            sum += tex2D(_MainTex, input.uv + float2(-offset.x, offset.y)) * 2;
            sum += tex2D(_MainTex, input.uv + float2(0, offset.y * 2));
            sum += tex2D(_MainTex, input.uv + float2(offset.x, offset.y)) * 2;
            sum += tex2D(_MainTex, input.uv + float2(offset.x * 2, 0));
            sum += tex2D(_MainTex, input.uv + float2(offset.x, -offset.y)) * 2;
            sum += tex2D(_MainTex, input.uv + float2(0, -offset.y * 2));
            sum += tex2D(_MainTex, input.uv + float2(-offset.x, -offset.y)) * 2;
            return sum / 12;
        }
        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma vertex Vertex
            #pragma fragment Down
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex Vertex
            #pragma fragment Up
            ENDCG
        }
    }
}
