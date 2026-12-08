// Shared hashing / noise helpers for the Graffiti paint system.
// Used by the compute simulation and by the surface bake shader.
#ifndef GRAFFITI_COMMON_INCLUDED
#define GRAFFITI_COMMON_INCLUDED

// Integer hash (lowbias32). Deterministic across GPUs.
uint GraffitiHash(uint x)
{
    x ^= x >> 16;
    x *= 0x7feb352du;
    x ^= x >> 15;
    x *= 0x846ca68bu;
    x ^= x >> 16;
    return x;
}

float GraffitiHash01(uint x)
{
    return (GraffitiHash(x) & 0x00FFFFFFu) * (1.0 / 16777216.0);
}

float GraffitiHash01(uint2 p, uint seed)
{
    return GraffitiHash01(p.x + GraffitiHash(p.y + GraffitiHash(seed)));
}

float GraffitiHashF3(float3 p)
{
    p = frac(p * 0.3183099 + float3(0.71, 0.113, 0.419));
    p *= 17.0;
    return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
}

// Smooth 3D value noise in [0,1]. Anchored to surface positions so edges do not swim.
float GraffitiValueNoise(float3 x)
{
    float3 i = floor(x);
    float3 f = frac(x);
    f = f * f * (3.0 - 2.0 * f);

    float n000 = GraffitiHashF3(i + float3(0, 0, 0));
    float n100 = GraffitiHashF3(i + float3(1, 0, 0));
    float n010 = GraffitiHashF3(i + float3(0, 1, 0));
    float n110 = GraffitiHashF3(i + float3(1, 1, 0));
    float n001 = GraffitiHashF3(i + float3(0, 0, 1));
    float n101 = GraffitiHashF3(i + float3(1, 0, 1));
    float n011 = GraffitiHashF3(i + float3(0, 1, 1));
    float n111 = GraffitiHashF3(i + float3(1, 1, 1));

    return lerp(lerp(lerp(n000, n100, f.x), lerp(n010, n110, f.x), f.y),
                lerp(lerp(n001, n101, f.x), lerp(n011, n111, f.x), f.y), f.z);
}

float GraffitiFbm(float3 p)
{
    return GraffitiValueNoise(p) * 0.55
         + GraffitiValueNoise(p * 2.13 + 7.31) * 0.30
         + GraffitiValueNoise(p * 4.37 + 3.17) * 0.15;
}

#endif
