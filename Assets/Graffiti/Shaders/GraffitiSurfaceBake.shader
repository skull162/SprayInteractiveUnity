// Rasterises a paintable mesh into UV space to bake per-texel surface data (MRT):
//   SV_Target0 PosMap    : object-space position, w = coverage / drip speed variation
//   SV_Target1 NormalMap : object-space normal (packed), w = drip lane strength
//   SV_Target2 FlowMap   : gravity direction in texel space, texel world size, UV island id
// Executed once per surface (and again when gravity or drip lanes change). Never rendered by cameras.
Shader "Hidden/Graffiti/SurfaceBake"
{
    SubShader
    {
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            Blend Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "UnityCG.cginc"
            #include "GraffitiCommon.hlsl"

            float2 _UVOffset;      // clip-space offset used to dilate islands into the gutter
            float3 _GravityLocal;  // object-space gravity direction (unit)
            float  _LaneFreq;      // 1 / object-space lane feature size
            float  _LaneCut;       // fraction of the surface without drip lanes

            struct appdata
            {
                float3 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 paintUV    : TEXCOORD0;
                float4 flowData   : TEXCOORD1; // xy gravity dir (texel space), z texel world size, w island id
            };

            struct v2f
            {
                float4 pos       : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                float3 normalOS   : TEXCOORD1;
                nointerpolation float4 flowData : TEXCOORD2;
            };

            struct FragOut
            {
                float4 position : SV_Target0;
                float4 normal   : SV_Target1;
                float4 flow     : SV_Target2;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float2 clip = v.paintUV * 2.0 - 1.0 + _UVOffset;
                #if UNITY_UV_STARTS_AT_TOP
                clip.y = -clip.y;
                #endif
                o.pos = float4(clip, 0.5, 1.0);
                o.positionOS = v.positionOS;
                o.normalOS = v.normalOS;
                o.flowData = v.flowData;
                return o;
            }

            FragOut frag(v2f i)
            {
                float3 p = i.positionOS;
                float3 g = _GravityLocal;
                float along = dot(p, g);
                float3 lateral = p - g * along;

                // Lanes are long streaks aligned with gravity; slight along-gravity term makes them wander.
                float laneNoise = GraffitiValueNoise(lateral * _LaneFreq + g * along * _LaneFreq * 0.015);
                float lane = saturate((laneNoise - _LaneCut) / max(1.0 - _LaneCut, 1e-3));
                float speedVar = GraffitiValueNoise(lateral * _LaneFreq * 0.31 + 41.7);

                FragOut o;
                o.position = float4(p, 0.5 + 0.5 * speedVar);
                o.normal = float4(normalize(i.normalOS) * 0.5 + 0.5, lane);
                o.flow = i.flowData;
                return o;
            }
            ENDHLSL
        }
    }
}
