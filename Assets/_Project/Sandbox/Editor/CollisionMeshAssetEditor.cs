using TW.Sandbox.Net;
using UnityEditor;
using UnityEngine;

namespace TW.Sandbox.EditorTools
{
    /// <summary>
    /// Draws a baked collision mesh as a summary instead of as its raw buffers.
    ///
    /// The vertex and index arrays are tens of thousands of entries on a real scenario, and Unity's default
    /// drawer renders a row for every one - which froze the editor for as long as the asset was selected.
    /// The data is untouched and still serialized; only the drawing changes.
    /// </summary>
    [CustomEditor(typeof(CollisionMeshAsset))]
    public class CollisionMeshAssetEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var mesh = (CollisionMeshAsset)target;

            DrawPropertiesExcluding(serializedObject, "m_Script", "vertices", "indices");
            serializedObject.ApplyModifiedProperties();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Baked geometry", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Vertices", mesh.VertexCount.ToString("N0"));
            EditorGUILayout.LabelField("Triangles", mesh.TriangleCount.ToString("N0"));

            // Roughly what it costs on disk and in memory: 24 bytes a vertex, 12 a triangle.
            long bytes = mesh.VertexCount * 24L + mesh.TriangleCount * 12L;
            EditorGUILayout.LabelField("Approx. size", $"{bytes / 1024f / 1024f:F2} MB");

            EditorGUILayout.HelpBox(
                "The vertex and index buffers are hidden here on purpose: drawing one row per entry is " +
                "what used to lock the editor up on a large scenario. They are still serialized - rebake " +
                "from the Collision Mesh Baker to change them.",
                MessageType.Info);
        }
    }
}
