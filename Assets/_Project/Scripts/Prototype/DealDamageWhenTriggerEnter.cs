using System.Collections.Generic;
using UnityEngine;

namespace TW
{
    public class DealDamageWhenTriggerEnter : DealDamageWhenTrigger
    {
        private const float DetectorDisableDelay = .1f;

        [SerializeField]
        protected bool destroyThisTriggerDetector = false;

        [SerializeField]
        List<Collider> triggerColliders = new List<Collider>();

        public override void OnEnable()
        {
            base.OnEnable();
            SetTriggerColliders(true);
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!HandleDamage(other)) return;

            if (destroyThisTriggerDetector) Invoke(nameof(DestroyThisTriggerDetector), DetectorDisableDelay);
            if (destroyWhenDamage) poolObject.ReturnToPool();
        }

        private void DestroyThisTriggerDetector()
        {
            SetTriggerColliders(false);
            enabled = false;
        }

        private void SetTriggerColliders(bool isEnabled)
        {
            foreach (Collider triggerCollider in triggerColliders)
            {
                if (triggerCollider != null) triggerCollider.enabled = isEnabled;
            }
        }
    }
}
