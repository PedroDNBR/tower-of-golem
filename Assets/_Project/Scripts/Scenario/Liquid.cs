using System.Collections.Generic;
using UnityEngine;

namespace TW
{
    [RequireComponent(typeof(MeshFilter))]
    public class Liquid : MonoBehaviour
    {
        private static readonly Vector3 WaveSource = new Vector3(2f, 0f, 2f);
        private const string EdgeBlendKeyword = "WATER_EDGEBLEND_ON";

        public float waveFrequency = 0.53f;
        public float waveHeight = 0.48f;
        public float waveLength = 0.71f;
        public bool edgeBlend = true;
        public bool forceFlatShading = true;

        private Camera cam;
        private Mesh mesh;
        private MeshFilter meshFilter;
        private Vector3[] vertices;

        public Camera PlayerCamera
        {
            get => cam;
            set
            {
                cam = value;
                StartLiquidSimulation();
            }
        }

        private void OnValidate() => StartLiquidSimulation();

        private void Start()
        {
            Invoke(nameof(FindPlayerCamera), 0.5f);
            StartLiquidSimulation();
        }

        private void Update()
        {
            CalculateWave();
            SetEdgeBlend();
        }

        private void StartLiquidSimulation()
        {
            if (!TryBuildMesh()) return;

            CalculateWave();
            SetEdgeBlend();
        }

        private void FindPlayerCamera()
        {
            List<Camera> camerasAvailable = new List<Camera>(Camera.allCameras);
            PlayerCamera = camerasAvailable.Find(x => x.enabled);
        }

        /// <summary>Splits shared vertices so each triangle can be shaded flat.</summary>
        private bool TryBuildMesh()
        {
            if (meshFilter == null) meshFilter = GetComponent<MeshFilter>();
            if (meshFilter == null || meshFilter.sharedMesh == null) return false;

            if (cam != null) cam.depthTextureMode |= DepthTextureMode.Depth;

            mesh = meshFilter.sharedMesh;

            Vector3[] oldVertices = mesh.vertices;
            int[] triangles = mesh.triangles;
            Vector3[] newVertices = new Vector3[triangles.Length];

            for (int i = 0; i < triangles.Length; i++)
            {
                newVertices[i] = oldVertices[triangles[i]];
                triangles[i] = i;
            }

            mesh.vertices = newVertices;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            mesh.RecalculateNormals();
            mesh.MarkDynamic();

            vertices = mesh.vertices;
            return true;
        }

        private void SetEdgeBlend()
        {
            if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.Depth)) edgeBlend = false;

            if (edgeBlend)
            {
                Shader.EnableKeyword(EdgeBlendKeyword);
                if (cam != null) cam.depthTextureMode |= DepthTextureMode.Depth;
            }
            else
            {
                Shader.DisableKeyword(EdgeBlendKeyword);
            }

            Shader.EnableKeyword("_EMISSION");
        }

        private void CalculateWave()
        {
            if (mesh == null || vertices == null) return;

            float phase = Time.time * Mathf.PI * 2.0f * waveFrequency;

            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 v = vertices[i];
                v.y = 0.0f;

                float dist = (Vector3.Distance(v, WaveSource) % waveLength) / waveLength;
                v.y = waveHeight * Mathf.Sin(phase + Mathf.PI * 2.0f * dist);

                vertices[i] = v;
            }

            mesh.vertices = vertices;
            mesh.RecalculateNormals();
        }
    }
}
