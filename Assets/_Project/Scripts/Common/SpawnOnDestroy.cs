using System.Collections.Generic;
using UnityEngine;

namespace TW
{
    public class SpawnOnDestroy : MonoBehaviour
    {
        [SerializeField]
        List<GameObjectsToSpawn> objects = new List<GameObjectsToSpawn>();

        [SerializeField]
        List<PoolObjectsToSpawn> poolObjects = new List<PoolObjectsToSpawn>();

        private void OnDestroy() => Spawn();

        private void OnDisable() => Spawn();

        private void Spawn()
        {
            foreach (GameObjectsToSpawn obj in objects)
            {
                Instantiate(
                    obj.objectToSpawn,
                    transform.position + obj.offsetPosition,
                    transform.rotation * obj.offsetRotation
                );
            }

            if (poolObjects.Count == 0 || ObjectPoolController.instance == null) return;

            foreach (PoolObjectsToSpawn obj in poolObjects)
            {
                ObjectPoolController.instance.Instantiate(
                    obj.Kind,
                    obj.id,
                    transform.position + obj.offsetPosition,
                    transform.rotation * obj.offsetRotation
                );
            }
        }
    }
}
