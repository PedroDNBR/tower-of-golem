using System.Collections;
using UnityEngine;

namespace TW
{
    public class DestroyOnContact : MonoBehaviour
    {
        public LayerMask mask;

        public PoolObject poolObject;

        private Coroutine destroyCoroutine;

        private void OnEnable() => destroyCoroutine = null;

        private void OnDisable()
        {
            if (destroyCoroutine == null) return;

            StopCoroutine(destroyCoroutine);
            destroyCoroutine = null;
        }

        private void OnTriggerEnter(Collider other)
        {
            // Overlapping colliders would otherwise queue a second release of the same object.
            if (destroyCoroutine != null) return;
            if ((mask.value & (1 << other.transform.gameObject.layer)) == 0) return;

            destroyCoroutine = StartCoroutine(DestroyObject());
        }

        private IEnumerator DestroyObject()
        {
            yield return new WaitForEndOfFrame();

            destroyCoroutine = null;
            poolObject.ReturnToPool();
        }
    }
}
