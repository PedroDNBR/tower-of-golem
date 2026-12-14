using System;
using UnityEngine;

namespace TW
{
    [Serializable]
    public class PoolGameObject
    {
        public GameObject prefab;
        public int defaultCapacity = 10;
        public int maxSize = 50;
    }

    [Serializable]
    public class SpellTypeGameObject : PoolGameObject
    {
        public string spellId;
    }
}
