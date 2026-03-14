using UnityEngine;

namespace TW
{
    public class RoamingState : IAIState
    {
        public void Enter(BaseAI baseAI)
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

            if (baseAI.finalDestination == null || baseAI.finalDestination == Vector3.zero) baseAI.finalDestination = baseAI.FindRoamingSpot();


            if (Vector3.Distance(baseAI.transform.position, baseAI.finalDestination) < baseAI.stoppingDistance + 1f)
            {
                baseAI.finalDestination = baseAI.FindRoamingSpot();
            }
            try
            {
                if (baseAI.agent.destination != baseAI.finalDestination)
                    baseAI.agent.SetDestination(baseAI.finalDestination);
            }
            catch (System.Exception)
            {
                Debug.Log(baseAI);
            }

            baseAI.HandleRotation();
        }

        public void Exit(BaseAI baseAI) { }
    }
}