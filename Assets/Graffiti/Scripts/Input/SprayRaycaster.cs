using System;
using UnityEngine;

namespace Graffiti
{
    public struct SprayHit
    {
        public PaintableSurface surface;
        public Vector3 point;
        public Vector3 normal;
        public Vector2 uv;
        public float distance;
        /// <summary>Triangle index on the MeshCollider (-1 for other colliders).</summary>
        public int triangleIndex;
    }

    /// <summary>
    /// Finds the paintable surface under an aim ray. Non-paintable colliders in front (wheels, props)
    /// block the spray; only colliders on the paintable layers can receive paint.
    /// </summary>
    [Serializable]
    public class SprayRaycaster
    {
        [Tooltip("Layers that can receive paint.")]
        public LayerMask paintableLayers = ~0;
        [Tooltip("Layers that block the spray (should include the paintable layers).")]
        public LayerMask blockingLayers = ~(1 << 2 | 1 << 5);
        public float maxDistance = 100f;

        public bool Cast(Ray ray, out SprayHit hit)
        {
            hit = default;
            if (!Physics.Raycast(ray, out RaycastHit rh, maxDistance, blockingLayers | paintableLayers, QueryTriggerInteraction.Ignore))
                return false;
            if (((1 << rh.collider.gameObject.layer) & paintableLayers) == 0)
                return false;
            var surface = PaintableSurface.FromCollider(rh.collider);
            if (surface == null || !surface.isActiveAndEnabled)
                return false;

            hit.surface = surface;
            hit.point = rh.point;
            hit.normal = rh.normal;
            hit.uv = rh.collider is MeshCollider ? rh.textureCoord : Vector2.zero;
            hit.distance = rh.distance;
            hit.triangleIndex = rh.collider is MeshCollider ? rh.triangleIndex : -1;
            return true;
        }
    }
}
