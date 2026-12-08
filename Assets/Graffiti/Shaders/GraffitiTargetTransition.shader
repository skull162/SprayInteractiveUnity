// Graffiti target transition: liquid ink curtain (UI overlay).
//   _Cover  0..1 : ink runs down from the top; columns advance at different speeds, drip lanes run ahead with
//                  rounded tips, a thin glowing rim (current spray colour) marks the liquid fronts.
//   _Reveal 0..1 : the ink drains downwards and leaves the new target.
Shader "Graffiti/TargetTransition"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _InkColor ("Ink", Color) = (0.03, 0.03, 0.04, 1)
        _RimColor ("Rim", Color) = (1, 0, 0.55, 1)
        _Cover ("Cover", Range(0, 1)) = 0
        _Reveal ("Reveal", Range(0, 1)) = 0
        _Seed ("Seed", Float) = 0
        _Aspect ("Aspect", Float) = 1.7778
    }
    SubShader
    {
        Tags { "Queue" = "Overlay" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" "CanUseSpriteAtlas" = "False" }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };

            float4 _InkColor, _RimColor;
            float _Cover, _Reveal, _Seed, _Aspect;

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            float hash1(float n) { return frac(sin(n * 127.1 + 311.7) * 43758.5453); }
            float noise1(float x)
            {
                float i = floor(x), f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(hash1(i), hash1(i + 1.0), f);
            }

            // Column speed (>= 1): broad waves + narrow drip lanes that run ahead.
            float speed(float x, float seed)
            {
                float broad = noise1(x * 6.0 + seed) * 0.55 + noise1(x * 13.0 + seed * 1.7) * 0.25;
                float lane = smoothstep(0.5, 0.92, noise1(x * 47.0 + seed * 3.1));
                return 1.0 + broad + 0.85 * lane * lane;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float x = i.uv.x, y = i.uv.y;
                float aa = max(fwidth(y), 1e-4) * 1.5;

                // Cover: front descends from the top; slowest column (speed 1) reaches the bottom exactly at _Cover = 1.
                float s = speed(x, _Seed);
                float front = 1.0 - _Cover * s * 1.03 - (s - 1.0) * 0.0;     // lanes are ahead of the main sheet
                float inCover = smoothstep(front - aa, front + aa, y);

                // Reveal: the ink sheet slides down (columns again at different speeds, so it drains in streams).
                float s2 = speed(x + 0.37, _Seed + 11.0);
                float top = 1.0 + 0.02 - _Reveal * s2 * 1.05;
                float belowTop = 1.0 - smoothstep(top - aa, top + aa, y);

                float ink = inCover * belowTop;
                if (ink <= 0.001) return 0;

                // Glowing liquid rims at the moving edges (cover front and drain top).
                float rimW = 0.018;
                float rimCover = (1.0 - smoothstep(0.0, rimW, y - front)) * step(front, y) * step(_Cover, 0.999);
                float rimTop = (1.0 - smoothstep(0.0, rimW, top - y)) * step(y, top) * step(0.001, _Reveal);
                float rim = saturate(max(rimCover, rimTop));

                // Wet sheen: soft vertical streaks in the ink body.
                float sheen = noise1(x * 180.0 + _Seed) * 0.5 + noise1(x * 31.0 + _Seed * 2.0) * 0.5;
                float3 col = _InkColor.rgb * (0.85 + 0.35 * sheen);
                col = lerp(col, _RimColor.rgb * 1.15, rim * 0.9);
                return fixed4(col, ink * i.color.a);
            }
            ENDCG
        }
    }
}
