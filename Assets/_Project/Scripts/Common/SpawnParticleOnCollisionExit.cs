using UnityEngine;

namespace TW
{
    public class SpawnParticleOnCollisionExit : MonoBehaviour
    {
        public LayerMask layer;

        public string particleName;

        private Vector3 lastContactPoint;
        private bool hasContactPoint;

        private void OnCollisionStay(Collision other)
        {
            if (!IsInLayer(other)) return;

            lastContactPoint = other.contacts[0].point;
            hasContactPoint = true;
        }

        private void OnCollisionExit(Collision other)
        {
            // Exit reports no contacts, so the particle uses the last point seen during Stay.
            if (!IsInLayer(other) || !hasContactPoint) return;

            ObjectPoolController.instance.InstantiateParticle(particleName, lastContactPoint, Quaternion.identity);
            hasContactPoint = false;
        }

        private bool IsInLayer(Collision other) => ((1 << other.gameObject.layer) & layer.value) != 0;
    }
}
