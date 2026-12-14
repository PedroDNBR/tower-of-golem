using System.Collections;
using UnityEngine;

namespace TW
{
    public class DestroyOnTime : MonoBehaviour
    {
        [SerializeField]
        float timer = 2f;

        [SerializeField]
        MonoBehaviour objectToDestroy;

        public PoolObject poolObject;

        private Coroutine destroyCoroutine;

        private void OnEnable()
        {
            if (poolObject == null)
            {
                Destroy(objectToDestroy == null ? gameObject : (Object)objectToDestroy, timer);
                return;
            }

            destroyCoroutine = StartCoroutine(AddToPoolOnTime());
        }

        private void OnDisable()
        {
            if (destroyCoroutine == null) return;

            StopCoroutine(destroyCoroutine);
            destroyCoroutine = null;
        }

        private IEnumerator AddToPoolOnTime()
        {
            yield return new WaitForSeconds(timer);

            destroyCoroutine = null;
            poolObject.ReturnToPool();
        }
    }
}
