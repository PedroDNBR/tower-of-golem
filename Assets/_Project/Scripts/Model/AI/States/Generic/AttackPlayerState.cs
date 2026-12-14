namespace TW
{
    public class AttackPlayerState : IAIState
    {
        public virtual void Enter(BaseAI baseAI)
        {
            baseAI.agent.avoidancePriority = 10;
        }

        public virtual void Execute(BaseAI baseAI)
        {
            if (baseAI.currentPlayerInsight == null)
            {
                baseAI.SwitchState(baseAI.StateSet.Get<RoamingState>());
                return;
            }

            if (!baseAI.enemyController.AnimatorController.GetIsBusyBool())
            {
                if (baseAI.currentSnapshot == null)
                {
                    baseAI.SwitchState(baseAI.followPlayerState);
                    return;
                }

                if (!baseAI.actionFlag && baseAI.recoveryTimer <= 0)
                    PlayAction(baseAI);
            }

            baseAI.HandleRotation(true);
        }

        protected static void PlayAction(BaseAI baseAI)
        {
            baseAI.enemyController.AnimatorController.PlayTargetAnimation(baseAI.currentSnapshot.anim, true);
            baseAI.recoveryTimer = baseAI.currentSnapshot.recoveryTime;
            baseAI.actionFlag = true;
            baseAI.currentSnapshot = null;
        }

        public virtual void Exit(BaseAI baseAI) { }
    }
}
