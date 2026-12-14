using System;
using UnityEngine;

namespace TW
{
    [Serializable]
    public class GameObjectName
    {
        public string colliderName;
        public GameObject gObject;
        public bool shouldNotDisable = false;
    }
}
