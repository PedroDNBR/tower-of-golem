using UnityEngine;

namespace TW
{
    public class KnightAvoidingHitState : IAIState
    {
        private const int BackOffChanceOutOfNine = 4;

        public void Enter(BaseAI baseAI)
        {
            if (baseAI is not Melee knight) return;

            knight.agent.avoidancePriority = 50;

            BaseAI blocker = knight.GetBlockingEnemy();
            if (blocker == null) return;

            knight.circlePos = knight.GetOppositePosition(blocker);
            knight.agent.SetDestination(knight.circlePos);
        }

        public void Execute(BaseAI baseAI)
        {
            if (baseAI.currentPlayerInsight == null)
            {
                baseAI.SwitchState(baseAI.StateSet.Get<RoamingState>());
                return;
            }

            float distanceToPlayer = Vector3.Distance(
                baseAI.transform.position, baseAI.currentPlayerInsight.transform.position);

            if (distanceToPlayer < baseAI.minAttackDistance && Random.Range(0, 9) < BackOffChanceOutOfNine)
            {
                baseAI.SwitchState(baseAI.StateSet.Get<KnightBackingOffState>());
                return;
            }

            if (Vector3.Distance(baseAI.transform.position, baseAI.circlePos) <= baseAI.stoppingDistance + .1f)
            {
                baseAI.SwitchState(baseAI.followPlayerState);
                return;
            }

            baseAI.HandleRotation(true);
        }

        public void Exit(BaseAI baseAI) => baseAI.circlePos = Vector3.zero;
    }
}
