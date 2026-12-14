using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class DealDamageWhenTrigger : MonoBehaviour
    {
        [SerializeField] protected bool canDamageOrigin = true;
        [SerializeField] protected float damage;
        [SerializeField] protected Elements element;

        [SerializeField]
        protected bool destroyWhenDamage = false;

        [SerializeField]
        protected bool ignoreOrigin = false;

        [SerializeField]
        protected List<DealDamageWhenTrigger> spawnDamageTriggersWhenDestroyed;

        [HideInInspector]
        public PlayerController playerController;

        public PoolObject poolObject;

        protected BaseHealth characterBaseHealth;

        public BaseHealth CharacterBaseHealth { set => characterBaseHealth = value; get => characterBaseHealth; }

        protected static bool IsServer => NetworkManager.Singleton == null || NetworkManager.Singleton.IsServer;

        public virtual void OnEnable() => enabled = IsServer;

        protected virtual void Start()
        {
            if (characterBaseHealth == null)
                characterBaseHealth = ComponentUtils.FindInHierarchy<BaseHealth>(gameObject);
        }

        /// <summary>Returns true when the hit landed, so callers can consume the projectile.</summary>
        protected virtual bool HandleDamage(Collider other)
        {
            if (!IsServer) return false;
            if (!ignoreOrigin && characterBaseHealth == null && playerController == null) return false;
            if (other.GetComponent<ShouldReceiveDamage>() == null) return false;

            BaseHealth health = ComponentUtils.FindInHierarchy<BaseHealth>(other);
            if (health == null) return false;

            if (!canDamageOrigin && characterBaseHealth == health) return false;

            // Routing through the player overload lets the AI credit threat to whoever hit it.
            if (playerController != null && health is EnemyHealth enemyHealth)
                enemyHealth.TakeDamage(element, damage, playerController);
            else
                health.TakeDamage(element, damage, gameObject);

            return true;
        }

        public virtual void OnDisable()
        {
            if (spawnDamageTriggersWhenDestroyed == null || spawnDamageTriggersWhenDestroyed.Count == 0) return;

            foreach (DealDamageWhenTrigger prefab in spawnDamageTriggersWhenDestroyed)
            {
                GameObject spawned = Instantiate(prefab.gameObject, transform.position, transform.rotation);

                DealDamageWhenTrigger trigger = spawned.GetComponent<DealDamageWhenTrigger>();
                if (trigger == null) continue;

                if (characterBaseHealth != null) trigger.CharacterBaseHealth = characterBaseHealth;
                if (playerController != null) trigger.playerController = playerController;
            }
        }
    }
}
