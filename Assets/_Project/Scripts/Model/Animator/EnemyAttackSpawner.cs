using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class EnemyAttackSpawner : NetworkBehaviour
    {
        [SerializeField]
        private List<AttackData> attackAttackDataList = new List<AttackData>();

        private readonly Dictionary<string, AttackData> attacks = new();

        private BaseHealth originHealth;

        private ProjectileTracker projectileTracker;

        public BaseHealth OriginHealth { set => originHealth = value; }

        private void Awake()
        {
            foreach (AttackData attack in attackAttackDataList)
                attacks[attack.attackName] = attack;

            projectileTracker = GetComponent<ProjectileTracker>();
        }

        /// <summary>Target of the "SpawnAttack" animation event.</summary>
        public void SpawnAttack(string name)
        {
            if (!IsServer || !attacks.TryGetValue(name, out AttackData attack)) return;

            attack.origin.gameObject.SetActive(true);
            ShootServerRpc(name, attack.origin.position, attack.origin.rotation);
        }

        [ServerRpc]
        public void ShootServerRpc(string name, Vector3 position, Quaternion rotation)
        {
            Shoot(name, position, rotation);
            ShootClientRpc(name, position, rotation);
        }

        [ClientRpc]
        public void ShootClientRpc(string name, Vector3 position, Quaternion rotation)
        {
            if (IsServer || IsLocalPlayer) return;
            Shoot(name, position, rotation);
        }

        private void Shoot(string name, Vector3 position, Quaternion rotation)
        {
            if (!attacks.TryGetValue(name, out AttackData attack)) return;

            attack.origin.gameObject.SetActive(true);

            PoolObject projectile = ObjectPoolController.instance.InstantiateSpell(attack.attackId, position, rotation);
            if (projectile == null) return;

            var tracked = projectile.GetComponent<AddToTrackedProjectiles>();
            if (tracked != null && projectileTracker != null)
                tracked.AddToTracker(projectileTracker, attack.attackId);

            var stopOnCollide = ComponentUtils.FindInHierarchy<StopProjectileWhenCollide>(projectile);
            if (stopOnCollide != null) stopOnCollide.origin = transform.root;

            // Only the server resolves damage, so only it needs the attacker's health.
            if (!IsServer) return;

            var dealDamage = ComponentUtils.FindInHierarchy<DealDamageWhenTrigger>(projectile);
            if (dealDamage != null) dealDamage.CharacterBaseHealth = originHealth;
        }
    }
}
