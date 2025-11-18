using System;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public abstract class EnemyController : MonoBehaviour
    {
        protected BaseAI baseAI;
        protected EnemyHealth enemyHealth;
        protected EnemyUI enemyUI;
        protected AnimatorController animatorController;
        protected EnemyAttackSpawner enemyAttackSpawner;
        protected EnemyNetwork enemyNetwork;
        protected EnemyAttackEnableColliders enemyAttackEnableColliders;
        protected SwitchStateAnimator switchStateAnimator;
        protected ChangeHealthValuesAnimator changeHealthValuesAnimator;

        public BaseAI BaseAI { get => baseAI; }
        public EnemyHealth EnemyHealth { get => enemyHealth; }
        public EnemyUI EnemyUI { get => enemyUI; }
        public AnimatorController AnimatorController { get => animatorController; }
        public EnemyAttackEnableColliders EnemyAttackEnableColliders { get => enemyAttackEnableColliders; }
        public EnemyAttackSpawner EnemyAttackSpawner { get => enemyAttackSpawner; }
        public SwitchStateAnimator SwitchStateAnimator { get => switchStateAnimator; }
        public ChangeHealthValuesAnimator ChangeHealthValuesAnimator { get => changeHealthValuesAnimator; }

        protected virtual void OnEnable()
        {
            enemyUI = GetComponent<EnemyUI>();
            baseAI = GetComponent<BaseAI>();
            enemyHealth = GetComponent<EnemyHealth>();
            enemyNetwork = GetComponent<EnemyNetwork>();
            animatorController = GetComponentInChildren<AnimatorController>();
            enemyAttackEnableColliders = GetComponentInChildren<EnemyAttackEnableColliders>();
            enemyAttackSpawner = GetComponentInChildren<EnemyAttackSpawner>();
            switchStateAnimator = GetComponentInChildren<SwitchStateAnimator>();
            changeHealthValuesAnimator = GetComponentInChildren<ChangeHealthValuesAnimator>();
        }

        protected virtual void Start()
        {
            if (DialogueMenu.instance != null)
            {
                baseAI.enabled = DialogueMenu.instance.dialogueFinished;
                DialogueMenu.instance.OnDialogStarted += () =>
                {
                    if (baseAI != null)
                    {
                        EnableDisableAI(false);

                        //animatorController.Animator.speed = 0;
                    }
                };
                DialogueMenu.instance.OnDialogEnded += () =>
                {
                    if (baseAI != null)
                    {
                        EnableDisableAI(true);

                        //animatorController.Animator.speed = 1;
                    }
                };
            }

            if (BossArea.instance != null)
                BossArea.instance.BossSpawned += () =>
                {
                    if (baseAI is not Boss)
                    {
                        EnableDisableAI(false);
                    }
                };

            enemyHealth.EnemyController = this;

            if (!NetworkManager.Singleton.IsServer) return;

            baseAI.EnemyController = this;
            baseAI.Init();

            animatorController.Agent = baseAI.Agent;
            animatorController.Init();

            if(switchStateAnimator != null)
                switchStateAnimator.EnemyController = this;

            if (changeHealthValuesAnimator != null)
                changeHealthValuesAnimator.enemyHealth = enemyHealth;


            if (enemyAttackSpawner != null)
            {
                enemyAttackSpawner.OriginHealth = enemyHealth;
            }
        }

        private void EnableDisableAI(bool enable)
        {
            baseAI.enabled = enable;
            if (baseAI.agent != null)
                baseAI.agent.enabled = enable;
        }

        public void SetHealthValuesInSlider()
        {
            enemyUI.HealthValueToSliderValue(enemyHealth.Health, enemyHealth.MaxHealth);
        }

        public void SetHealthListener() =>
            enemyHealth.onHealthChanged += enemyUI.HealthValueToSliderValue;

        public void UnsetHealthListener() =>
            enemyHealth.onHealthChanged -= enemyUI.HealthValueToSliderValue;

        //protected virtual void Die()
        //{
        //    if (!NetworkManager.Singleton.IsServer) return;

        //    baseAI.Die();
        //    baseAI.enabled = false;
        //    enemyAttackEnableColliders.DestroyAllColliders();
        //    if (enemyAttackSpawner != null)
        //    {
        //        enemyAttackSpawner.enabled = false;
        //    }
        //    animatorController.enabled = false;
        //    DieServerRpc();
        //    Destroy(enemyHealth);
        //}

        //[ServerRpc]
        //public void DieServerRpc()
        //{
        //    DieClientRpc();
        //}

        //[ClientRpc]
        //public void DieClientRpc()
        //{
        //    enemyHealth.InvokeHealthUpdateCallback();
        //    enemyHealth.enabled = false;
        //    if (enemyUI != null)
        //    {
        //        enemyUI.SetEnemyStatsVisible(false);
        //        enemyUI.enabled = false;
        //    }
        //}
    }
}
