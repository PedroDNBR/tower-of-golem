using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Pool;

namespace TW
{
    public class ObjectPoolController : MonoBehaviour
    {
        public static ObjectPoolController instance;

        [SerializeField]
        List<SpellTypeGameObject> availableSpells = new List<SpellTypeGameObject>();

        [SerializeField]
        List<SpellTypeGameObject> availableParticles = new List<SpellTypeGameObject>();

        public Dictionary<string, IObjectPool<PoolObject>> spellsPool = new();
        public Dictionary<string, IObjectPool<PoolObject>> particlesPool = new();

        private readonly Dictionary<string, GameObject> spellPrefabs = new();
        private readonly Dictionary<string, GameObject> particlePrefabs = new();

        private void Awake() => instance = this;

        private void Start()
        {
            SetupPool(availableSpells, spellPrefabs, spellsPool);
            SetupPool(availableParticles, particlePrefabs, particlesPool);
        }

        private void SetupPool(
            List<SpellTypeGameObject> available,
            Dictionary<string, GameObject> prefabs,
            Dictionary<string, IObjectPool<PoolObject>> pools)
        {
            foreach (SpellTypeGameObject item in available)
            {
                prefabs[item.spellId] = item.prefab;

                pools[item.spellId] = new ObjectPool<PoolObject>(
                    createFunc: () => CreateItem(item.spellId, prefabs, pools),
                    actionOnGet: poolObject => poolObject.gameObject.SetActive(true),
                    actionOnRelease: poolObject => poolObject.gameObject.SetActive(false),
                    actionOnDestroy: poolObject => Destroy(poolObject.gameObject),
                    collectionCheck: true,
                    defaultCapacity: item.defaultCapacity,
                    maxSize: item.maxSize
                );
            }
        }

        private PoolObject CreateItem(
            string itemId,
            Dictionary<string, GameObject> prefabs,
            Dictionary<string, IObjectPool<PoolObject>> pools)
        {
            GameObject instantiated = Instantiate(prefabs[itemId], Vector3.zero, Quaternion.identity);
            PoolObject poolObject = instantiated.GetComponent<PoolObject>();
            poolObject.onReturnToPool += () => pools[itemId].Release(poolObject);
            return poolObject;
        }

        public PoolObject InstantiateSpell(string spellId, Vector3 targetPosition, Quaternion targetRotation) =>
            Take(spellsPool, spellId, targetPosition, targetRotation);

        public PoolObject InstantiateParticle(string particleId, Vector3 targetPosition, Quaternion targetRotation) =>
            Take(particlesPool, particleId, targetPosition, targetRotation);

        public PoolObject Instantiate(PoolKind kind, string id, Vector3 targetPosition, Quaternion targetRotation) =>
            kind == PoolKind.Particle
                ? InstantiateParticle(id, targetPosition, targetRotation)
                : InstantiateSpell(id, targetPosition, targetRotation);

        private static PoolObject Take(
            Dictionary<string, IObjectPool<PoolObject>> pools,
            string id,
            Vector3 targetPosition,
            Quaternion targetRotation)
        {
            if (!pools.TryGetValue(id, out IObjectPool<PoolObject> pool))
            {
                Debug.LogError($"No pool registered for id '{id}'");
                return null;
            }

            PoolObject pooledObject = pool.Get();
            pooledObject.transform.SetPositionAndRotation(targetPosition, targetRotation);
            return pooledObject;
        }
    }
}
