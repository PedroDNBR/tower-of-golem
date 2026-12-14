using UnityEngine;

namespace TW
{
    public class StopProjectileWhenCollide : MonoBehaviour
    {
        public Transform origin;
        public LayerMask ignoreLayer;

        [SerializeField]
        public float delayToStop = 0.01f;

        [SerializeField]
        Vector3 centerDetection;

        [SerializeField]
        Vector3 extentDetection;

        private Projectile projectile;
        private bool stopExecution;

        private float cachedProjectileSpeed;
        private float cachedProjectileGravity;

        private static int hitboxLayer = -1;
        private static int groundLayer;
        private static int bossGroundLayer;

        void OnEnable()
        {
            CacheLayers();

            if (projectile == null)
            {
                projectile = GetComponent<Projectile>();
                cachedProjectileSpeed = projectile.Speed;
                cachedProjectileGravity = projectile.Gravity;
            }
            else
            {
                // Pooled objects come back stopped; restore what the prefab shipped with.
                projectile.Speed = cachedProjectileSpeed;
                projectile.Gravity = cachedProjectileGravity;
                projectile.enabled = true;
            }

            ResolveOrigin();
            stopExecution = false;
        }

        private static void CacheLayers()
        {
            if (hitboxLayer != -1) return;

            hitboxLayer = LayerMask.NameToLayer("Hitbox");
            groundLayer = LayerMask.NameToLayer("Ground");
            bossGroundLayer = LayerMask.NameToLayer("BossGround");
        }

        private void ResolveOrigin()
        {
            if (origin != null) return;

            var damageWhenTriggerEnter = GetComponent<DealDamageWhenTriggerEnter>();
            if (damageWhenTriggerEnter?.CharacterBaseHealth == null) return;

            origin = damageWhenTriggerEnter.CharacterBaseHealth.transform.root;
        }

        private void FixedUpdate()
        {
            if (projectile == null || stopExecution) return;

            ResolveOrigin();

            Vector3 worldCenter = transform.position + transform.rotation * centerDetection;
            Collider[] overlaps = Physics.OverlapBox(
                worldCenter, extentDetection / 2, transform.rotation, ignoreLayer);

            Transform hitboxTransform = null;
            Transform scenarioTransform = null;

            foreach (Collider other in overlaps)
            {
                if (other.transform.root == origin) continue;

                int layer = other.gameObject.layer;
                if (layer == hitboxLayer) hitboxTransform = other.transform;
                else if (layer == groundLayer || layer == bossGroundLayer) scenarioTransform = other.transform;
            }

            Transform anchor = hitboxTransform != null ? hitboxTransform : scenarioTransform;
            if (anchor == null) return;

            transform.parent = anchor;
            stopExecution = true;

            if (delayToStop >= 0) Invoke(nameof(StopProjectile), delayToStop);
            else StopProjectile();
        }

        private void StopProjectile()
        {
            projectile.Speed = 0;
            projectile.Gravity = 0;
            projectile.enabled = false;
        }

        void OnDrawGizmos()
        {
            Gizmos.color = Color.red;
            Vector3 worldCenter = transform.position + transform.rotation * centerDetection;
            Gizmos.matrix = Matrix4x4.TRS(worldCenter, transform.rotation, Vector3.one);
            Gizmos.DrawWireCube(Vector3.zero, extentDetection);
        }
    }
}
