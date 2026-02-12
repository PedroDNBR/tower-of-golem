using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class DealDamageWhenOverlapBox : DealDamageWhenTrigger
    {
        public Vector3 boxOffset = Vector3.zero;
        public Vector3 boxSize = Vector3.one;

        [SerializeField] float damageInterval = .2f;
        private float nextDamageTime = 0f;

        public LayerMask damageMask;

        private void FixedUpdate()
        {
            if (NetworkManager.Singleton == null && !NetworkManager.Singleton.IsServer) return;
                
            if (Time.time >= nextDamageTime)
            {
                Collider[] colliders = Physics.OverlapBox(transform.position + boxOffset, boxSize / 2, transform.rotation, damageMask);
                if (colliders.Length > 0)
                {
                    for (int i = 0; i < colliders.Length; i++)
                    {
                        HandleDamage(colliders[i]);
                        nextDamageTime = Time.time + damageInterval;
                    }
                }
            }
        }

        private void OnDrawGizmos()
        {
            Gizmos.DrawCube(transform.position + boxOffset, boxSize);
        }
    }
}
