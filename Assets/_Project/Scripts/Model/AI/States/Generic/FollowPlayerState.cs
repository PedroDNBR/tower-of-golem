using UnityEngine;

namespace TW
{
    public class FollowPlayerState : IAIState
    {
        public virtual void Enter(BaseAI baseAI)
        {
            baseAI.agent.stoppingDistance = baseAI.stoppingDistance;
        }

        public virtual void Execute(BaseAI baseAI)
        {
            if (baseAI.currentPlayerInsight == null)
            {
                baseAI.SwitchState(baseAI.StateSet.Get<EnemyRoamingState>());
                return;
            }

            if (!baseAI.enemyController.AnimatorController.GetIsBusyBool())
            {
                if (!baseAI.actionFlag)
                {
                    if (TryPickAction(baseAI))
                    {
                        baseAI.SwitchState(baseAI.StateSet.Get<AttackPlayerState>());
                        return;
                    }
                }
                else
                {
                    TickRecovery(baseAI);
                }
            }

            baseAI.agent.SetDestination(baseAI.currentPlayerInsight.transform.position);
            baseAI.HandleRotation();
        }

        protected static bool TryPickAction(BaseAI baseAI)
        {
            Vector3 dir = baseAI.currentPlayerInsight.transform.position - baseAI.transform.position;
            dir.y = 0;
            dir.Normalize();

            float distance = Vector3.Distance(baseAI.transform.position, baseAI.currentPlayerInsight.transform.position);
            float angle = Vector2.Angle(baseAI.transform.forward, dir);

            baseAI.currentSnapshot = baseAI.GetAction(distance, angle);
            return baseAI.currentSnapshot != null;
        }

        protected static bool TickRecovery(BaseAI baseAI)
        {
            if (baseAI.recoveryTimer <= 0) return false;

            baseAI.recoveryTimer -= Time.deltaTime;
            if (baseAI.recoveryTimer > 0) return false;

            baseAI.actionFlag = false;
            return true;
        }

        public virtual void Exit(BaseAI baseAI) { }
    }
}
