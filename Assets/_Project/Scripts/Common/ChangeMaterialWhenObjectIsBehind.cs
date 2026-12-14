using System.Collections.Generic;
using UnityEngine;

namespace TW
{
    public class ChangeMaterialWhenObjectIsBehind : MonoBehaviour
    {
        public MeshRenderer meshRenderer;

        [SerializeField]
        List<ObjectMaterials> materials = new List<ObjectMaterials>();

        private readonly List<Material> currentMaterials = new();

        private void Start()
        {
            meshRenderer = GetComponent<MeshRenderer>();
            meshRenderer.GetMaterials(currentMaterials);
        }

        public void ChangeToNormalMaterial() => Apply(normal: true);

        public void ChangeToTransparentMaterial() => Apply(normal: false);

        private void Apply(bool normal)
        {
            if (meshRenderer == null || currentMaterials.Count == 0) return;

            foreach (ObjectMaterials material in materials)
            {
                if (material.materialIndex < 0 || material.materialIndex >= currentMaterials.Count) continue;
                currentMaterials[material.materialIndex] = normal ? material.normalMaterial : material.transparentMaterial;
            }

            meshRenderer.SetMaterials(currentMaterials);
        }
    }
}
