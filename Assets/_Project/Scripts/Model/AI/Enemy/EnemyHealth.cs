using UnityEngine;
using Unity.Netcode;

namespace TW
{
    public class EnemyHealth : BaseHealth
    {
        private const float HealthPerExtraPlayer = .1f;

        [SerializeField]
        protected string staggeredAnimNameString = "Staggered";
        [SerializeField]
        protected string damagedAnimNameString = "Damaged";

        [SerializeField]
        private float maxDamageUntilStagger = 20f;

        public float minVelocityToDealDamage = 8f;
        public float totalVelocity;
        public bool canBeStaggerd = true;

        /// <summary>Damage dealt, origin.</summary>
        public System.Action<float, GameObject> onDamage;

        private float damageUntilStagger = 0;

        private EnemyController enemyController;

        public EnemyController EnemyController { set => enemyController = value; }

        protected Vector3 previousPosition;

        protected override void Start()
        {
            InitOnHealthChangedAction();
            if (!IsServer) return;

            maxHealth.Value *= ScaleWithPlayerCount(HealthPerExtraPlayer);
            health.Value = maxHealth.Value;
        }

        protected static float ScaleWithPlayerCount(float perExtraPlayer)
        {
            int extraPlayers = Mathf.Max(0, NetworkManager.Singleton.ConnectedClientsList.Count - 1);
            return 1 + extraPlayers * perExtraPlayer;
        }

        protected virtual void FixedUpdate()
        {
            if (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsServer) return;

            totalVelocity = ((transform.position - previousPosition) / Time.deltaTime).magnitude;
            previousPosition = transform.position;
        }

        public override float TakeDamage(Elements damageType, float damage, GameObject origin)
        {
            float dealt = base.TakeDamage(damageType, damage, origin);
            if (dealt <= 0) return dealt;

            PlayHitReaction(dealt);
            onDamage?.Invoke(dealt, origin);

            return dealt;
        }

        public float TakeDamage(Elements damageType, float damage, PlayerController player)
        {
            float dealt = TakeDamage(damageType, damage, player.gameObject);
            if (dealt > 0) enemyController.BaseAI.RegisterDamage(player, dealt);

            return dealt;
        }

        private void PlayHitReaction(float dealt)
        {
            damageUntilStagger += dealt;

            bool shouldStagger = health.Value > 0 && canBeStaggerd && damageUntilStagger > maxDamageUntilStagger;
            if (!shouldStagger)
            {
                enemyController.AnimatorController.PlayTargetAnimation(damagedAnimNameString);
                return;
            }

            enemyController.AnimatorController.PlayTargetAnimation(staggeredAnimNameString, true);
            damageUntilStagger = 0;
        }
    }
}
