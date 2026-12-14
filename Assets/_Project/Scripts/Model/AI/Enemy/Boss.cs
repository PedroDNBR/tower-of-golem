using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace TW
{
    public class Boss : BaseAI
    {
        private const float RetargetInterval = 3f;

        public List<Transform> weaponsTransform;

        public override void Init()
        {
            base.Init();
            SwitchState(StateSet.Get<EnemyRoamingState>());
        }

        private void Start()
        {
            StartCoroutine(DrawPlayerToAttack());
        }

        public override void SwitchState(IAIState newState)
        {
            if (AreAllWeaponsAreDisabled() && newState is not UnarmedState)
            {
                base.SwitchState(StateSet.Get<UnarmedState>());
                return;
            }

            base.SwitchState(newState);
        }

        private IEnumerator DrawPlayerToAttack()
        {
            var wait = new WaitForSeconds(RetargetInterval);

            while (true)
            {
                yield return wait;

                PlayerController bestTarget = GetBestTarget();
                if (bestTarget != null) currentPlayerInsight = bestTarget;
            }
        }

        public bool AreAllWeaponsAreDisabled()
        {
            foreach (Transform weapon in weaponsTransform)
            {
                if (weapon != null && weapon.gameObject.activeSelf) return false;
            }

            return true;
        }
    }
}
