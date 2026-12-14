using System;
using TW.Sandbox.Sim;
using UnityEngine;

namespace TW.Sandbox.Net
{
    /// <summary>
    /// The level's collision geometry, baked once from the scenario mesh into fixed-point. Stores Fix64
    /// raw longs for the vertices, never floats, for the same reason the attack and hurtbox tables do: a
    /// float re-parsed per platform could round differently and desync a contact. The index buffer is
    /// plain ints (3 per triangle). Static config - the same asset loads on every peer, so it never goes
    /// on the wire.
    /// </summary>
    [CreateAssetMenu(menuName = "TW/Sandbox/Collision Mesh")]
    public class CollisionMeshAsset : ScriptableObject
    {
        [Tooltip("Scenario this was baked from; for traceability and rebaking.")]
        public GameObject source;

        // Hidden from the inspector on purpose. They are still serialized exactly as before - this only
        // stops the default drawer rendering one row per element, which on a real scenario is tens of
        // thousands of them and locks the editor up for as long as the asset is selected. The counts are
        // shown instead, by CollisionMeshAssetEditor.

        /// <summary>Fix64 raw, 3 per vertex, in world space as the scenario sits in the scene.</summary>
        [HideInInspector] public long[] vertices = Array.Empty<long>();

        /// <summary>3 per triangle, indexing into vertices.</summary>
        [HideInInspector] public int[] indices = Array.Empty<int>();

        [Tooltip("Broad-phase cell size in metres. Only affects speed/memory, never the contacts. " +
                 "0 uses the sim default. A couple of body-widths is usually right.")]
        [Min(0f)]
        public float cellSize = 2f;

        public int VertexCount => vertices.Length / 3;
        public int TriangleCount => indices.Length / 3;

        /// <summary>Decoded vertex for gizmos/preview; float is fine here, this never feeds the sim.</summary>
        public Vector3 VertexFloat(int i) => new Vector3(
            Fix64.FromRaw(vertices[i * 3 + 0]).ToFloat(),
            Fix64.FromRaw(vertices[i * 3 + 1]).ToFloat(),
            Fix64.FromRaw(vertices[i * 3 + 2]).ToFloat());

        public CollisionMesh ToRuntime()
        {
            var verts = new FixVector3[VertexCount];
            for (int i = 0; i < verts.Length; i++)
                verts[i] = new FixVector3(
                    Fix64.FromRaw(vertices[i * 3 + 0]),
                    Fix64.FromRaw(vertices[i * 3 + 1]),
                    Fix64.FromRaw(vertices[i * 3 + 2]));

            Fix64 cell = cellSize > 0f ? Fix64.FromFloat(cellSize) : default;
            return new CollisionMesh(verts, indices, cell);
        }
    }
}
