using UnityEngine;

namespace TW
{
    public class DealDamageWhenTriggerStay : DealDamageWhenTrigger
    {
        [SerializeField] float damageInterval = .2f;

        private float nextDamageTime = 0f;

        private void OnTriggerStay(Collider other)
        {
            if (!IsServer || Time.time < nextDamageTime) return;

            HandleDamage(other);
            nextDamageTime = Time.time + damageInterval;
        }
    }
}
