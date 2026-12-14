using Unity.Netcode;
using UnityEngine;

namespace TW
{
    [RequireComponent(typeof(Rigidbody))]
    public class PlayerDealDamageOnCollision : NetworkBehaviour
    {
        private const float KnockbackScale = .1f;

        [SerializeField]
        protected float damageMultiplier = 1.5f;

        /// <summary>Owner-written so the impact speed is measured where the input actually happens.</summary>
        public NetworkVariable<float> totalVelocity = new NetworkVariable<float>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        public PlayerController playerController;

        private Rigidbody rigid;
        private Vector3 previousPosition;
        private Elements type;

        public Elements Type { set => type = value; get => type; }

        private void Start() => rigid = GetComponent<Rigidbody>();

        private void FixedUpdate()
        {
            if (!IsLocalPlayer) return;

            totalVelocity.Value = ((transform.position - previousPosition) / Time.deltaTime).magnitude;
            previousPosition = transform.position;
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!IsLocalPlayer) return;
            if (other.GetComponent<ShouldReceiveDamage>() == null) return;

            EnemyHealth enemy = other.transform.gameObject.GetComponentInParent<EnemyHealth>();
            if (enemy == null) return;

            float impactVelocity = totalVelocity.Value - enemy.totalVelocity;
            if (impactVelocity <= 0) return;

            NetworkObject enemyNetwork = enemy.GetComponent<NetworkObject>();
            if (enemyNetwork != null && enemyNetwork.IsSpawned)
                ReportCollisionVelocityServerRpc(impactVelocity, new NetworkObjectReference(enemyNetwork));

            Vector3 knockback = (rigid.transform.position - enemy.transform.position).normalized;
            rigid.AddForce(knockback * (impactVelocity * KnockbackScale), ForceMode.Impulse);
        }

        [ServerRpc]
        void ReportCollisionVelocityServerRpc(float impactVelocity, NetworkObjectReference enemyHit)
        {
            if (!enemyHit.TryGet(out NetworkObject retrievedObject)) return;

            EnemyHealth enemy = retrievedObject.GetComponentInParent<EnemyHealth>();
            if (enemy == null || impactVelocity < enemy.minVelocityToDealDamage) return;

            enemy.TakeDamage(type, impactVelocity * damageMultiplier, playerController);
        }
    }
}
