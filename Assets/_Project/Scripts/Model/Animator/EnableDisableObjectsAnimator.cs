using System.Collections.Generic;
using UnityEngine;

namespace TW
{
    public class EnableDisableObjectsAnimator : MonoBehaviour
    {
        [SerializeField]
        private List<GameObjectName> gameObjects = new List<GameObjectName>();

        private readonly Dictionary<string, GameObjectName> objects = new();

        private void Start()
        {
            foreach (GameObjectName entry in gameObjects)
                objects[entry.colliderName] = entry;
        }

        /// <summary>Animation event; accepts a comma separated list of object names.</summary>
        public void EnableGameObject(string name) => SetGameObjects(name, true);

        public void DisableGameObject(string name) => SetGameObjects(name, false);

        private void SetGameObjects(string name, bool isEnabled)
        {
            foreach (string objectName in name.Split(','))
            {
                if (objects.TryGetValue(objectName, out GameObjectName entry) && entry.gObject != null)
                    entry.gObject.SetActive(isEnabled);
            }
        }

        public void DestroyAllColliders()
        {
            foreach (GameObjectName entry in gameObjects)
            {
                if (entry.gObject != null) Destroy(entry.gObject);
            }
        }

        public void DisableAll()
        {
            foreach (GameObjectName entry in objects.Values)
            {
                if (!entry.shouldNotDisable && entry.gObject != null) entry.gObject.SetActive(false);
            }
        }
    }
}
