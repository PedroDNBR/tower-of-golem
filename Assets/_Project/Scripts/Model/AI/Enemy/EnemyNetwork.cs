using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace TW
{
    public abstract class EnemyNetwork : NetworkBehaviour
    {
        private const float DeathAnimationDuration = 3f;
        private const string DeadAnimName = "Dead";

        protected EnemyController enemyController;
        protected EnemyUI enemyUI;
        protected EnemyHealth enemyHealth;
        protected AnimatorController animatorController;
        protected Animator animator;

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            enemyController = GetComponent<EnemyController>();
            enemyUI = GetComponent<EnemyUI>();
            enemyHealth = GetComponent<EnemyHealth>();
            animatorController = GetComponentInChildren<AnimatorController>();
            animator = GetComponentInChildren<Animator>();

            if (enemyUI != null) enemyUI.enabled = IsServer;
            enemyHealth.enabled = IsServer;
            enemyHealth.InitOnHealthChangedAction();
            animatorController.enabled = IsServer;

            if (IsServer) return;

            // Only the server resolves damage, so clients keep no live damage colliders.
            foreach (var trigger in GetComponentsInChildren<DealDamageWhenTriggerEnter>())
                trigger.enabled = false;

            foreach (var receiver in GetComponentsInChildren<ShouldReceiveDamage>())
                receiver.enabled = false;
        }

        public override void OnNetworkDespawn()
        {
            Die();
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            PlayDetachedDeathAnimation();
            base.OnDestroy();
        }

        protected virtual void Die()
        {
            enemyController.BaseAI.Die();
            enemyController.BaseAI.enabled = false;
            enemyController.EnemyAttackEnableColliders?.DestroyAllColliders();

            if (enemyController.EnemyAttackSpawner != null)
                enemyController.EnemyAttackSpawner.enabled = false;
        }

        /// <summary>The corpse outlives this object, so the rig is reparented before the enemy is torn down.</summary>
        private void PlayDetachedDeathAnimation()
        {
            if (animator == null) return;

            Destroy(GetComponent<NetworkAnimator>());
            Destroy(animatorController);

            animator.transform.SetParent(null);
            animator.enabled = true;
            animator.SetBool(Constants.isBusyString, true);
            animator.CrossFade(DeadAnimName, 0);

            Invoke(nameof(DisableAnimator), DeathAnimationDuration);
        }

        private void DisableAnimator()
        {
            if (animatorController != null) animatorController.enabled = false;
            if (animator != null) animator.enabled = false;
        }
    }
}
