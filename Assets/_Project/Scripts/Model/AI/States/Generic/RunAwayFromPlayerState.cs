using UnityEngine;
using UnityEngine.AI;

namespace TW
{
    public class RunAwayFromPlayerState : IAIState
    {
        private const float FleeSpeedMultiplier = 2.5f;

        private float cachedSpeed;
        private bool spedUp;

        public void Enter(BaseAI baseAI)
        {
            Vector3 fleeTarget;
            if (baseAI.currentPlayerInsight != null)
            {
                Vector3 awayFromPlayer = (baseAI.transform.position - baseAI.currentPlayerInsight.transform.position).normalized;
                fleeTarget = baseAI.transform.position
                    + awayFromPlayer * Random.Range(8f, 12f)
                    + baseAI.GetLocationAroundPosition(0, 3f);
            }
            else
            {
                fleeTarget = baseAI.transform.position + baseAI.GetLocationAroundPosition(10f, 14f);
            }

            if (!NavMesh.SamplePosition(fleeTarget, out NavMeshHit hit, 2f, NavMesh.AllAreas))
            {
                Debug.LogWarning($"{baseAI.name}: no valid flee position found", baseAI);
                return;
            }

            baseAI.circlePos = hit.position;
            baseAI.agent.SetDestination(hit.position);

            cachedSpeed = baseAI.walkSpeed;
            baseAI.walkSpeed *= FleeSpeedMultiplier;
            spedUp = true;
        }

        public void Execute(BaseAI baseAI)
        {
            if (Vector3.Distance(baseAI.transform.position, baseAI.agent.destination) < baseAI.stoppingDistance + 0.5f)
            {
                baseAI.SwitchState(baseAI.StateSet.Get<RoamingState>());
                return;
            }

            baseAI.HandleRotation();
        }

        public void Exit(BaseAI baseAI)
        {
            baseAI.currentPlayerInsight = null;

            if (!spedUp) return;
            baseAI.walkSpeed = cachedSpeed;
            spedUp = false;
        }
    }
}
