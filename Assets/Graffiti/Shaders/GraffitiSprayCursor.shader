// Procedural ring drawn on a quad at the spray hit point: shows aim, brush radius and colour.
Shader "Graffiti/SprayCursor"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Thickness ("Ring Thickness", Range(0.005, 0.2)) = 0.045
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Thickness;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv * 2.0 - 1.0;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float r = length(i.uv);
                float aa = fwidth(r) * 1.5;
                float outer = 1.0 - smoothstep(1.0 - aa, 1.0, r);
                float inner = smoothstep(1.0 - _Thickness - aa, 1.0 - _Thickness, r);
                float ring = outer * inner;
                float shadowRing = (1.0 - smoothstep(1.0 - _Thickness - aa * 2.0, 1.0 - _Thickness, r)) * smoothstep(1.0 - _Thickness * 2.2 - aa, 1.0 - _Thickness * 2.2, r);
                float centerDot = 1.0 - smoothstep(0.035, 0.035 + aa, r);
                half3 col = lerp(half3(0.05, 0.05, 0.05), _Color.rgb, saturate(ring + centerDot));
                float alpha = saturate(ring + centerDot + shadowRing * 0.55) * _Color.a;
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}
