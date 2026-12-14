using UnityEngine;
using UnityEngine.AI;

namespace TW
{
    public class Melee : BaseAI
    {
        private const float BlockerScanLateralOffset = 0.45f;
        private const float BlockerScanRadiusRatio = 0.6f;

        public Vector3 backoffPos = Vector3.zero;
        public float backoffCooldown = 0f;

        public override void Init()
        {
            base.Init();
            SwitchState(StateSet.Get<EnemyRoamingState>());
            enemyController.EnemyHealth.onDeath += UnregisterFromCommander;
        }

        protected override void SetFollowPlayerState() => followPlayerState = StateSet.Get<KnightFollowPlayerState>();

        private void UnregisterFromCommander()
        {
            if (AICommander.Instance != null) AICommander.Instance.Unregister(this);
        }

        public BaseAI GetBlockingEnemy()
        {
            if (currentPlayerInsight == null) return null;

            GetBlockerScanVolume(out Vector3 scanCenter, out float scanRadius, BlockerScanRadiusRatio);

            Collider[] overlaps = Physics.OverlapSphere(scanCenter, scanRadius, detectionLayer);
            foreach (Collider overlap in overlaps)
            {
                BaseAI otherAI = overlap.GetComponentInParent<BaseAI>() ?? overlap.GetComponentInChildren<BaseAI>();
                if (otherAI != null && otherAI != this) return otherAI;
            }

            return null;
        }

        public Vector3 GetOppositePosition(BaseAI blocker)
        {
            if (currentPlayerInsight == null || blocker == null) return transform.position;

            Vector3 playerPos = currentPlayerInsight.transform.position;
            Vector3 toBlocker = (blocker.transform.position - playerPos).normalized;

            Vector3 lateralOffset = Random.value < 0.7f
                ? Vector3.Cross(Vector3.up, toBlocker).normalized
                : Vector3.Cross(toBlocker, Vector3.up).normalized;

            Vector3 offsetDir = (-toBlocker + lateralOffset * 0.8f).normalized;
            Vector3 targetPos = playerPos + offsetDir * Random.Range(2.75f, 3.75f);

            return NavMesh.SamplePosition(targetPos, out NavMeshHit hit, 4f, NavMesh.AllAreas)
                ? hit.position
                : transform.position;
        }

        /// <summary>Volume between this enemy and the player, nudged right so neighbours queue instead of stacking.</summary>
        private void GetBlockerScanVolume(out Vector3 center, out float radius, float radiusRatio)
        {
            Vector3 playerPos = currentPlayerInsight.transform.position;
            Vector3 toPlayer = (playerPos - transform.position).normalized;
            Vector3 rightOffset = Vector3.Cross(Vector3.up, toPlayer) * BlockerScanLateralOffset;

            center = Vector3.Lerp(playerPos, transform.position, 0.5f) + rightOffset;
            radius = Vector3.Distance(playerPos, transform.position) * radiusRatio;
        }

        protected void OnDrawGizmos()
        {
            if (currentPlayerInsight == null) return;

            GetBlockerScanVolume(out Vector3 scanCenter, out float scanRadius, 0.65f);
            Gizmos.color = Color.white;
            Gizmos.DrawWireSphere(scanCenter, scanRadius);
        }
    }
}
