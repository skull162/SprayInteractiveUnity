// Paint layer drawn on top of a paintable surface's original material (same mesh, separate renderer).
// Unpainted texels are fully transparent, so the original surface stays untouched.
// Wet paint is glossy, thick paint/drips get a height-derived normal, and a projection
// mode keeps colours readable regardless of scene lighting (like projection-mapped graffiti).
Shader "Graffiti/PaintOverlay"
{
    Properties
    {
        [HideInInspector] _PaintTex ("Paint", 2D) = "black" {}
        [HideInInspector] _StateTex ("State", 2D) = "black" {}
        [Enum(UV0,0,UV1,1)] _UVChannel ("Paint UV Channel", Float) = 0
        _BumpStrength ("Paint Thickness Relief", Range(0, 0.02)) = 0.006
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-50" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "PaintOverlay"
            Tags { "LightMode" = "UniversalForward" }

            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_PaintTex); SAMPLER(sampler_PaintTex);
            TEXTURE2D(_StateTex); SAMPLER(sampler_StateTex);

            CBUFFER_START(UnityPerMaterial)
                float _UVChannel;
                float _BumpStrength;
            CBUFFER_END

            // Per-renderer (MaterialPropertyBlock)
            float4 _PaintTexelSize; // x = 1/res, y = res

            // Global look controls (GraffitiManager)
            float _GraffitiProjection;  // 0 = lit paint, 1 = projection style (lighting independent)
            float _GraffitiEmission;
            float _GraffitiGloss;
            float _GraffitiBrightness;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = _UVChannel > 0.5 ? v.uv1 : v.uv0;
                return o;
            }

            float Height(float2 uv)
            {
                float v = SAMPLE_TEXTURE2D_LOD(_StateTex, sampler_StateTex, uv, 0).r;
                return v / (v + 1.5);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float4 paint = SAMPLE_TEXTURE2D(_PaintTex, sampler_PaintTex, i.uv);
                clip(paint.a - 0.003);
                float4 state = SAMPLE_TEXTURE2D(_StateTex, sampler_StateTex, i.uv);

                float3 N = normalize(i.normalWS);

                // Paint relief: height gradient in UV space -> screen derivatives -> surface gradient bump.
                float t = _PaintTexelSize.x;
                float hL = Height(i.uv - float2(t, 0));
                float hR = Height(i.uv + float2(t, 0));
                float hD = Height(i.uv - float2(0, t));
                float hU = Height(i.uv + float2(0, t));
                float2 dHduv = float2(hR - hL, hU - hD) / (2.0 * t) * _BumpStrength;
                float2 duvdx = ddx(i.uv);
                float2 duvdy = ddy(i.uv);
                float dhdx = dot(dHduv, duvdx);
                float dhdy = dot(dHduv, duvdy);
                float3 sx = ddx(i.positionWS);
                float3 sy = ddy(i.positionWS);
                float3 r1 = cross(sy, N);
                float3 r2 = cross(N, sx);
                float det = dot(sx, r1);
                float3 grad = sign(det) * (dhdx * r1 + dhdy * r2);
                float3 Np = normalize(abs(det) * N - grad);
                if (any(isnan(Np)))
                    Np = N;

                float3 albedo = paint.rgb;
                float wet = saturate(state.g);
                float3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);

                Light mainLight = GetMainLight();
                float ndl = saturate(dot(Np, mainLight.direction));
                float3 ambient = SampleSH(Np);

                float smoothness = lerp(0.3, 0.93, wet) * _GraffitiGloss;
                float specPower = exp2(10.0 * smoothness + 1.0);
                float3 H = normalize(mainLight.direction + V);
                float specTerm = pow(saturate(dot(Np, H)), specPower) * (specPower + 8.0) / (8.0 * PI);
                float specLevel = lerp(0.02, 0.22, wet) * _GraffitiGloss;
                float3 spec = mainLight.color * ndl * specTerm * specLevel;

                float fresnel = pow(1.0 - saturate(dot(Np, V)), 4.0);
                float perceptualRoughness = 1.0 - smoothness;
                float3 reflection = GlossyEnvironmentReflection(reflect(-V, Np), perceptualRoughness, 1.0);
                spec += reflection * (0.04 + 0.5 * fresnel) * wet * _GraffitiGloss;

                float3 lit = albedo * (mainLight.color * ndl + ambient);
                // Projection style: pigment shows at full strength, only a hint of relief shading.
                float relief = saturate(0.82 + 0.18 * dot(Np, N) + 0.25 * (dot(Np, V) - dot(N, V)));
                float3 projected = albedo * relief;

                float3 color = lerp(lit, projected, _GraffitiProjection) * _GraffitiBrightness;
                color += albedo * _GraffitiEmission;
                color += spec;

                // Wet sheen on paint ridges (drips, thick build-up) facing the key light; fades as paint dries.
                float3 ridge = Np - N;
                float sheen = saturate(dot(ridge, normalize(mainLight.direction + V)) * 5.0);
                color += sheen * sheen * wet * _GraffitiGloss * 0.45 * (mainLight.color * 0.5 + 0.5);

                float a = saturate(paint.a);
                return half4(color * a, a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
