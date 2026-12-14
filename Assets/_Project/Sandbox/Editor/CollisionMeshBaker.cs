using System.Collections.Generic;
using System.IO;
using TW.Sandbox.Net;
using TW.Sandbox.Sim;
using UnityEditor;
using UnityEngine;

namespace TW.Sandbox.EditorTools
{
    /// <summary>
    /// Bakes the level's collision geometry into a fixed-point triangle soup the sim can roll on.
    ///
    /// Point it at the scenario AS IT SITS IN THE SCENE (so the world transform and the FBX import scale
    /// are baked in), pick whether to read the MeshColliders or the visible MeshFilters, and click. Every
    /// vertex is taken to world space and stored as Fix64 raw longs, identical on every peer.
    ///
    /// Window: TW > Sandbox > Collision Mesh Baker.
    /// </summary>
    public class CollisionMeshBaker : EditorWindow
    {
        [SerializeField] private GameObject source;
        [SerializeField] private bool useMeshColliders = true;
        [SerializeField] private float cellSize = 2f;
        [SerializeField] private string outputFolder = "Assets/_Project/Sandbox/Baked";

        private string status = "";

        [MenuItem("TW/Sandbox/Collision Mesh Baker")]
        public static void Open() => GetWindow<CollisionMeshBaker>("Collision Mesh Baker");

        private void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "Bakes the scenario's triangles into fixed-point collision geometry. Drag the arena as it " +
                "sits in the SCENE (not the raw FBX), so its world position, rotation and scale are baked " +
                "in. Read MeshColliders when the level has them; otherwise read the visible meshes.",
                MessageType.Info);

            source = (GameObject)EditorGUILayout.ObjectField("Scenario (in scene)", source, typeof(GameObject), true);
            useMeshColliders = EditorGUILayout.Toggle("Use mesh colliders", useMeshColliders);
            cellSize = Mathf.Max(0f, EditorGUILayout.FloatField("Broad-phase cell size", cellSize));
            outputFolder = EditorGUILayout.TextField("Output folder", outputFolder);

            EditorGUILayout.Space();

            using (new EditorGUI.DisabledScope(source == null))
            {
                if (GUILayout.Button("Bake collision mesh", GUILayout.Height(30))) status = Bake();
            }

            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.None);
        }

        private string Bake()
        {
            var vertices = new List<long>();
            var indices = new List<int>();

            int meshesUsed = useMeshColliders ? CollectFromColliders(vertices, indices)
                                              : CollectFromFilters(vertices, indices);

            if (meshesUsed == 0)
                return useMeshColliders
                    ? "No non-trigger MeshColliders with a mesh found under the scenario. Try unticking " +
                      "'Use mesh colliders' to read the visible meshes instead."
                    : "No readable MeshFilters found under the scenario.";

            return WriteAsset(vertices, indices, meshesUsed);
        }

        /// <summary>Appends a mesh's triangles, transformed to world space and converted to Fix64 raw.</summary>
        private static void Append(Mesh mesh, Transform t, List<long> vertices, List<int> indices)
        {
            Vector3[] local = mesh.vertices;
            int[] tris = mesh.triangles;
            Matrix4x4 toWorld = t.localToWorldMatrix;

            int baseIndex = vertices.Count / 3;

            foreach (Vector3 v in local)
            {
                Vector3 world = toWorld.MultiplyPoint3x4(v);
                vertices.Add(Fix64.FromFloat(world.x).Raw);
                vertices.Add(Fix64.FromFloat(world.y).Raw);
                vertices.Add(Fix64.FromFloat(world.z).Raw);
            }

            foreach (int index in tris) indices.Add(baseIndex + index);
        }

        private int CollectFromColliders(List<long> vertices, List<int> indices)
        {
            int used = 0;
            foreach (MeshCollider collider in source.GetComponentsInChildren<MeshCollider>(true))
            {
                if (collider.isTrigger || collider.sharedMesh == null) continue;
                Append(collider.sharedMesh, collider.transform, vertices, indices);
                used++;
            }
            return used;
        }

        private int CollectFromFilters(List<long> vertices, List<int> indices)
        {
            int used = 0;
            foreach (MeshFilter filter in source.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Append(filter.sharedMesh, filter.transform, vertices, indices);
                used++;
            }
            return used;
        }

        private string WriteAsset(List<long> vertices, List<int> indices, int meshesUsed)
        {
            if (!Directory.Exists(outputFolder)) Directory.CreateDirectory(outputFolder);

            string path = Path.Combine(outputFolder, $"Collision_{source.name}.asset").Replace('\\', '/');

            CollisionMeshAsset asset = AssetDatabase.LoadAssetAtPath<CollisionMeshAsset>(path);
            bool isNew = asset == null;
            if (isNew) asset = CreateInstance<CollisionMeshAsset>();

            asset.source = source;
            asset.vertices = vertices.ToArray();
            asset.indices = indices.ToArray();
            asset.cellSize = cellSize;

            if (isNew) AssetDatabase.CreateAsset(asset, path);
            else EditorUtility.SetDirty(asset);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // Report the world-space Y span, the fastest way to spot a scenario placed off the ground.
            float lowestY = float.MaxValue, highestY = float.MinValue;
            for (int i = 1; i < vertices.Count; i += 3)
            {
                float y = Fix64.FromRaw(vertices[i]).ToFloat();
                lowestY = Mathf.Min(lowestY, y);
                highestY = Mathf.Max(highestY, y);
            }

            return $"Baked {path}\n{asset.TriangleCount} triangles from {asset.VertexCount} vertices " +
                   $"across {meshesUsed} mesh(es), Y from {lowestY:F2} to {highestY:F2} m.\n" +
                   "Assign it to the Sandbox Sim Runner's Collision Mesh field.";
        }
    }
}
