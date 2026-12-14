using System;
using UnityEngine;

namespace TW
{
    [Serializable]
    public abstract class ObjectsToSpawn
    {
        public Vector3 offsetPosition;
        public Quaternion offsetRotation = new Quaternion(1, 1, 1, 1);
    }

    [Serializable]
    public class GameObjectsToSpawn : ObjectsToSpawn
    {
        public GameObject objectToSpawn;
    }

    [Serializable]
    public class PoolObjectsToSpawn : ObjectsToSpawn
    {
        /// <summary>Kept as the old method name so existing prefabs keep working.</summary>
        public string instantiateFunctionName;
        public string id;

        public PoolKind Kind =>
            instantiateFunctionName == nameof(ObjectPoolController.InstantiateParticle)
                ? PoolKind.Particle
                : PoolKind.Spell;
    }
}
