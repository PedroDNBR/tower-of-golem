using System.Collections.Generic;
using UnityEngine;

namespace TW.Sandbox.EditorTools
{
    /// <summary>
    /// Approximates a primitive collider with a chain of spheres along its longest axis.
    ///
    /// The sphere count is derived from the shape rather than fixed: a long thin sword needs many small
    /// spheres to be covered without gaps, while a chunky torso needs one or two. A fixed count gives
    /// exactly the failure you see otherwise - a sword represented by three tiny beads with holes
    /// between them.
    /// </summary>
    public static class ColliderSpheres
    {
        /// <summary>Centre-to-centre spacing as a fraction of the radius. Below 2 the spheres overlap.</summary>
        private const float SpacingFactor = 1.2f;

        private const int MaxSpheres = 24;

        public static IEnumerable<(Vector3 world, float radius)> Approximate(
            Collider collider, float radiusScale = 1f, int minSpheres = 1, int forcedCount = 0)
        {
            Transform t = collider.transform;
            Vector3 lossy = t.lossyScale;
            float uniformScale = (Mathf.Abs(lossy.x) + Mathf.Abs(lossy.y) + Mathf.Abs(lossy.z)) / 3f;

            Bounds local = LocalBounds(collider);
            int axis = LongestAxis(local.size);

            float length = local.size[axis];
            float localRadius = Mathf.Min(local.size[(axis + 1) % 3], local.size[(axis + 2) % 3]) * 0.5f;

            // The collider's local size ignores the scale of the bone it hangs on, so convert to metres.
            float radius = Mathf.Max(0.02f, localRadius * uniformScale * radiusScale);
            float worldLength = length * uniformScale;

            int count = forcedCount > 0
                ? forcedCount
                : Mathf.Clamp(Mathf.CeilToInt(worldLength / Mathf.Max(radius * SpacingFactor, 0.001f)), minSpheres, MaxSpheres);

            for (int i = 0; i < count; i++)
            {
                float f = count == 1 ? 0.5f : (float)i / (count - 1);

                Vector3 point = local.center;
                point[axis] = local.min[axis] + localRadius + (length - localRadius * 2f) * f;

                yield return (t.TransformPoint(point), radius);
            }
        }

        public static bool IsPrimitive(Collider collider) =>
            collider is BoxCollider || collider is SphereCollider || collider is CapsuleCollider;

        private static Bounds LocalBounds(Collider collider)
        {
            switch (collider)
            {
                case BoxCollider box:
                    return new Bounds(box.center, box.size);
                case SphereCollider sphere:
                    return new Bounds(sphere.center, Vector3.one * sphere.radius * 2f);
                case CapsuleCollider capsule:
                {
                    Vector3 size = Vector3.one * capsule.radius * 2f;
                    size[capsule.direction] = capsule.height;
                    return new Bounds(capsule.center, size);
                }
                default:
                    return new Bounds(Vector3.zero, Vector3.one * 0.2f);
            }
        }

        private static int LongestAxis(Vector3 size)
        {
            if (size.x >= size.y && size.x >= size.z) return 0;
            return size.y >= size.z ? 1 : 2;
        }
    }
}
