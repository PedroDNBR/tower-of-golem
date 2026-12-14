using UnityEngine;

namespace TW
{
    public class KnightAttackPlayerState : AttackPlayerState
    {
        public override void Execute(BaseAI baseAI)
        {
            if (baseAI.currentPlayerInsight == null)
            {
                baseAI.SwitchState(baseAI.StateSet.Get<RoamingState>());
                return;
            }

            float distanceToPlayer = Vector3.Distance(
                baseAI.transform.position, baseAI.currentPlayerInsight.transform.position);

            if (distanceToPlayer < baseAI.minAttackDistance)
            {
                baseAI.SwitchState(baseAI.StateSet.Get<KnightBackingOffState>());
                return;
            }

            if (baseAI is Melee knight && knight.GetBlockingEnemy() != null)
            {
                baseAI.SwitchState(baseAI.StateSet.Get<KnightAvoidingHitState>());
                return;
            }

            if (!baseAI.enemyController.AnimatorController.GetIsBusyBool())
            {
                if (!baseAI.actionFlag && baseAI.recoveryTimer <= 0 && baseAI.currentSnapshot != null)
                    PlayAction(baseAI);

                baseAI.SwitchState(baseAI.followPlayerState);
                return;
            }

            baseAI.HandleRotation(true);
        }
    }
}
