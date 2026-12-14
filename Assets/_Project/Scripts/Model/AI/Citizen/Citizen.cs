using UnityEngine;

namespace TW
{
    public class Citizen : BaseAI
    {
        private const float FleeAnimationBoost = 2f;

        public override void Init()
        {
            base.Init();
            enemyController.EnemyHealth.onDamage += SwitchToRunAwayFromPlayerState;
        }

        protected override float ForwardAnimationMultiplier =>
            currentState is RunAwayFromPlayerState ? FleeAnimationBoost : 1f;

        protected void SwitchToRunAwayFromPlayerState(float damage, GameObject origin)
        {
            PlayerController playerController = ComponentUtils.FindInHierarchy<PlayerController>(origin);
            if (playerController == null) return;

            currentPlayerInsight = playerController;
            SwitchState(StateSet.Get<RunAwayFromPlayerState>());
        }
    }
}
