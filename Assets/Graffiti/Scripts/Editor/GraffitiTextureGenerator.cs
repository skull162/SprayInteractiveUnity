using UnityEngine;

namespace Graffiti.Editor
{
    /// <summary>One-off editor-time generators for the demo surface textures (tileable where it matters).</summary>
    public static class GraffitiTextureGenerator
    {
        static float Fbm(float x, float y, int octaves, float seed)
        {
            float sum = 0f, amp = 0.5f, freq = 1f;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * Mathf.PerlinNoise(x * freq + seed, y * freq + seed * 1.7f);
                freq *= 2.03f;
                amp *= 0.5f;
            }
            return sum;
        }

        /// <summary>Tileable fbm via 4-way blend of offset samples.</summary>
        static float TileFbm(float u, float v, float scale, int octaves, float seed)
        {
            float a = Fbm(u * scale, v * scale, octaves, seed);
            float b = Fbm((u - 1f) * scale, v * scale, octaves, seed);
            float c = Fbm(u * scale, (v - 1f) * scale, octaves, seed);
            float d = Fbm((u - 1f) * scale, (v - 1f) * scale, octaves, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), v);
        }

        /// <summary>GLSL-style smoothstep (Mathf.SmoothStep interpolates between its first two arguments instead).</summary>
        static float Smoothstep(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        static uint Hash(uint x)
        {
            x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; x ^= x >> 16;
            return x;
        }

        public static Color32[] Concrete(int size)
        {
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size, v = y / (float)size;
                    float broad = TileFbm(u, v, 4f, 5, 11.3f);
                    float fine = TileFbm(u, v, 32f, 3, 3.1f);
                    float stain = Smoothstep(0.55f, 0.75f, TileFbm(u, v, 2.5f, 4, 47.9f));
                    float pore = (Hash((uint)(x * 7919 + y * 104729)) & 1023) / 1023f;
                    float poreDark = pore > 0.985f ? 0.55f : pore > 0.96f ? 0.82f : 1f;
                    float l = 0.78f + (broad - 0.5f) * 0.22f + (fine - 0.5f) * 0.12f - stain * 0.08f;
                    l *= poreDark;
                    byte b = (byte)Mathf.Clamp(l * 255f, 0, 255);
                    byte bw = (byte)Mathf.Clamp(l * 250f, 0, 255);
                    px[y * size + x] = new Color32(b, b, bw, 255);
                }
            }
            return px;
        }

        public static Color32[] WeatheredPaint(int size)
        {
            var px = new Color32[size * size];
            var paint = new Color(0.74f, 0.83f, 0.88f);
            var primer = new Color(0.55f, 0.57f, 0.56f);
            var rust = new Color(0.45f, 0.24f, 0.12f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size, v = y / (float)size;
                    float wear = Fbm(u * 6f, v * 6f, 5, 3.7f);
                    float rustMask = Smoothstep(0.66f, 0.74f, Fbm(u * 9f, v * 9f, 5, 21.1f) * 0.7f + wear * 0.3f);
                    float primerMask = Smoothstep(0.62f, 0.68f, wear);
                    float grime = Fbm(u * 40f, v * 3f, 3, 8.8f);
                    float speck = (Hash((uint)(x * 1973 + y * 9277)) & 1023) / 1023f;
                    Color c = Color.Lerp(paint, primer, primerMask * 0.7f);
                    c = Color.Lerp(c, rust, rustMask * 0.85f);
                    c *= 0.92f + grime * 0.12f;
                    if (speck > 0.992f) c = Color.Lerp(c, rust, 0.6f);
                    px[y * size + x] = c;
                }
            }
            return px;
        }

        public static Color32[] SoftDot(int size)
        {
            var px = new Color32[size * size];
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = new Vector2(x + 0.5f - half, y + 0.5f - half).magnitude / half;
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * (3f - 2f * a);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            }
            return px;
        }
    }
}
