using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class EnemyAttackEnableColliders : MonoBehaviour
    {
        [SerializeField]
        private List<DamageCollider> colliders = new List<DamageCollider>();

        private readonly Dictionary<string, Collider> damageColliders = new();

        private static bool IsServer => NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;

        private void Start()
        {
            if (!IsServer) return;

            foreach (DamageCollider damageCollider in colliders)
                damageColliders[damageCollider.colliderName] = damageCollider.collider;
        }

        /// <summary>Animation event; accepts a comma separated list of collider names.</summary>
        public void EnableDamageColliders(string name) => SetDamageColliders(name, true);

        public void DisableDamageColliders(string name) => SetDamageColliders(name, false);

        private void SetDamageColliders(string name, bool isEnabled)
        {
            if (!IsServer) return;

            foreach (string colliderName in name.Split(','))
            {
                if (damageColliders.TryGetValue(colliderName, out Collider damageCollider))
                    damageCollider.enabled = isEnabled;
            }
        }

        public void DestroyAllColliders()
        {
            foreach (DamageCollider damageCollider in colliders)
            {
                if (damageCollider.collider != null) Destroy(damageCollider.collider.gameObject);
            }
        }

        public void DisableAll()
        {
            foreach (Collider damageCollider in damageColliders.Values)
            {
                if (damageCollider != null) damageCollider.enabled = false;
            }
        }
    }
}
