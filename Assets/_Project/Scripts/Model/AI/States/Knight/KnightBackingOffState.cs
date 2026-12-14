using UnityEngine;
using UnityEngine.AI;

namespace TW
{
    public class KnightBackingOffState : IAIState
    {
        private const float BackoffDistance = 2.5f;
        private const float BackoffCooldown = 1.25f;
        private const float AngleStep = 45f;

        public void Enter(BaseAI baseAI)
        {
            if (baseAI is not Melee knight) return;

            knight.backoffPos = FindBackoffPosition(knight);
            if (knight.agent.isOnNavMesh) knight.agent.SetDestination(knight.backoffPos);

            knight.backoffCooldown = BackoffCooldown;
            knight.agent.avoidancePriority = 60;
        }

        public void Execute(BaseAI baseAI)
        {
            if (baseAI is not Melee knight) return;

            knight.backoffCooldown -= Time.deltaTime;

            if (Vector3.Distance(knight.transform.position, knight.backoffPos) < 0.75f || knight.backoffCooldown <= 0)
            {
                knight.SwitchState(knight.followPlayerState);
                return;
            }

            knight.HandleRotation(true);
        }

        public void Exit(BaseAI baseAI)
        {
            if (baseAI is Melee knight) knight.backoffPos = Vector3.zero;
        }

        private static Vector3 FindBackoffPosition(Melee knight)
        {
            if (knight.currentPlayerInsight == null) return knight.transform.position;

            Vector3 toPlayer = knight.currentPlayerInsight.transform.position - knight.transform.position;
            Vector3 backDirection = -toPlayer.normalized;

            for (int i = 0; i < Constants.backingOffMaxAttempts; i++)
            {
                float angleOffset = i == 0 ? 0 : (i % 2 == 0 ? 1 : -1) * AngleStep * ((i + 1) / 2);
                Vector3 rotatedDir = Quaternion.Euler(0, angleOffset, 0) * backDirection;
                Vector3 targetPos = knight.transform.position + rotatedDir * BackoffDistance;

                if (NavMesh.SamplePosition(targetPos, out NavMeshHit hit, 5f, NavMesh.AllAreas))
                    return hit.position;
            }

            return knight.transform.position;
        }
    }
}
