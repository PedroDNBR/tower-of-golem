namespace TW
{
    public class KnightFollowPlayerState : FollowPlayerState
    {
        public override void Enter(BaseAI baseAI)
        {
            base.Enter(baseAI);

            if (AICommander.Instance != null)
                AICommander.Instance.Register(baseAI);
        }

        public override void Execute(BaseAI baseAI)
        {
            if (baseAI.currentPlayerInsight == null)
            {
                baseAI.SwitchState(baseAI.StateSet.Get<RoamingState>());
                return;
            }

            if (!baseAI.enemyController.AnimatorController.GetIsBusyBool())
            {
                if (!baseAI.actionFlag)
                {
                    if (TryPickAction(baseAI))
                    {
                        baseAI.SwitchState(baseAI.StateSet.Get<KnightAttackPlayerState>());
                        return;
                    }
                }
                else if (TickRecovery(baseAI))
                {
                    return;
                }
            }

            baseAI.agent.SetDestination(baseAI.currentPlayerInsight.transform.position);
            baseAI.HandleRotation();
        }
    }
}
