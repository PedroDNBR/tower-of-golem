using UnityEngine;
using UnityEngine.AI;

namespace TW
{
    public class CircleAroundPlayerState : IAIState
    {
        private const float RepathInterval = 1.5f;

        private Vector3 relativeOffset;
        private float time;

        public void Enter(BaseAI baseAI)
        {
            baseAI.agent.stoppingDistance = baseAI.stoppingDistance;
            time = 0;
            relativeOffset = baseAI.GetLocationAroundPosition(7f, 8f);
            FollowNewPosition(baseAI);
        }

        public void Execute(BaseAI baseAI)
        {
            if (baseAI.currentPlayerInsight == null)
            {
                baseAI.SwitchState(baseAI.StateSet.Get<RoamingState>());
                return;
            }

            time += Time.deltaTime;
            if (time > RepathInterval)
            {
                FollowNewPosition(baseAI);
                time = 0;
            }

            Vector3 targetPos = baseAI.currentPlayerInsight.transform.position + relativeOffset;
            if (Vector3.Distance(baseAI.transform.position, targetPos) < baseAI.stoppingDistance + 0.4f)
                relativeOffset = baseAI.GetLocationAroundPosition(7f, 10f);

            baseAI.HandleRotation(true);
        }

        public void Exit(BaseAI baseAI)
        {
            relativeOffset = Vector3.zero;
            time = 0;
        }

        private void FollowNewPosition(BaseAI baseAI)
        {
            if (baseAI.currentPlayerInsight == null) return;

            Vector3 targetPos = baseAI.currentPlayerInsight.transform.position + relativeOffset;

            if (!NavMesh.SamplePosition(targetPos, out NavMeshHit hit, 2f, NavMesh.AllAreas)) return;

            baseAI.circlePos = hit.position;
            baseAI.agent.SetDestination(hit.position);
        }
    }
}
