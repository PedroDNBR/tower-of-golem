using UnityEngine;

namespace TW
{
    public class ProjectileTracker : MonoBehaviour
    {
        public Transform trackedProjectile;
        public string id;
        public PoolObject poolObject;

        /// <summary>Animation event; releases the projectile the current attack spawned.</summary>
        public void DestroyTrackedProjectile()
        {
            if (trackedProjectile == null) return;

            if (!string.IsNullOrEmpty(id) && poolObject != null &&
                ObjectPoolController.instance.spellsPool.TryGetValue(id, out var pool))
            {
                pool.Release(poolObject);
                return;
            }

            Destroy(trackedProjectile.gameObject);
        }
    }
}
