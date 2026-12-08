using System.Runtime.InteropServices;
using UnityEngine;

namespace Graffiti
{
    /// <summary>
    /// One aerosol stamp. Layout must match <c>struct Stamp</c> in PaintSimulation.compute (96 bytes).
    /// Built in world space by <see cref="AerosolBrush"/>, converted to object space by the engine.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PaintStamp
    {
        public Vector3 position;
        public float radius;
        public Vector3 axis;
        public float amount;
        public Vector4 color;
        public float seed;
        public float density;
        public float overspray;
        public float coreFraction;
        public float dropletCount;
        public float dropletSize;
        public float wetness;
        public float spread;
        /// <summary>
        /// Multiplies the GPU culling reach and depth tolerance. 1 for perpendicular stamps (V0.1);
        /// larger for oblique 6DoF stamps whose footprint is stretched along the surface.
        /// </summary>
        public float reachScale;
        /// <summary>
        /// Multiplies the along-axis depth tolerance. 0/1 for V0.1 stamps; oblique stamps need ~1 + 1.8 tan(theta) so
        /// the far side of the elongated halo (which lies further along the spray axis) is not clipped.
        /// </summary>
        public float depthScale;
        public float reserved1;
        public float reserved2;

        public const int Stride = 96;
    }
}
