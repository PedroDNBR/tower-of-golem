using UnityEngine;

namespace TW
{
    public class RoamingState : IAIState
    {
        public virtual void Enter(BaseAI baseAI)
        {
            baseAI.finalDestination = baseAI.FindRoamingSpot();
            baseAI.agent.SetDestination(baseAI.finalDestination);
        }

        public virtual void Execute(BaseAI baseAI)
        {
            if (baseAI.currentPlayerInsight != null)
            {
                baseAI.SwitchState(baseAI.followPlayerState);
                return;
            }

            if (baseAI.finalDestination == Vector3.zero ||
                Vector3.Distance(baseAI.transform.position, baseAI.finalDestination) < baseAI.stoppingDistance + 1f)
            {
                baseAI.finalDestination = baseAI.FindRoamingSpot();
            }

            if (baseAI.agent.isOnNavMesh && baseAI.agent.destination != baseAI.finalDestination)
                baseAI.agent.SetDestination(baseAI.finalDestination);

            baseAI.HandleRotation();
        }

        public virtual void Exit(BaseAI baseAI) { }
    }
}
