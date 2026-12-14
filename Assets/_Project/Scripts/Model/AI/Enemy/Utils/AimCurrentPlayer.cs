using UnityEngine;

namespace TW
{
    /// <summary>Aims at the tracked player on enable, then switches itself off for the next attack.</summary>
    public class AimCurrentPlayer : MonoBehaviour
    {
        private const float AimHalfAngle = 45f;
        private const float ForwardTargetDistance = 20f;

        [SerializeField]
        Transform debugTarget;

        private EnemyController enemyController;

        void OnEnable()
        {
            if (debugTarget != null)
            {
                transform.LookAt(debugTarget.position);
                return;
            }

            enemyController ??= GetComponentInParent<EnemyController>();

            PlayerController player = enemyController != null && enemyController.BaseAI != null
                ? enemyController.BaseAI.currentPlayerInsight
                : null;

            if (player == null) return;

            Transform root = transform.root;
            Vector3 direction = root.position - player.transform.position;
            float angle = Vector3.SignedAngle(-root.forward, direction, root.up);

            // Outside the cone the attack fires straight ahead rather than snapping around.
            Vector3 target = angle < AimHalfAngle && angle > -AimHalfAngle
                ? player.transform.position
                : root.position + root.forward * ForwardTargetDistance;

            transform.LookAt(target);
        }

        private void LateUpdate() => gameObject.SetActive(false);
    }
}
