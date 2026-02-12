using System;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class EnableBossfightOnDefeatingMinions : MonoBehaviour
    {
        [SerializeField]
        int minGuardDeath = 10;

        int currentDeadGuards = 0;

        [SerializeField]
        int minCitizensDeath = 10;

        int currentDeadCitizens = 0;

        public Action onCitizenDefeated;

        public Action onGuardsDefeated;

        private void Start()
        {
            Invoke(nameof(SetListeners), 0.1f);
        }

        private void SetListeners()
        {
            NetworkGameManager networkGameManager = (NetworkGameManager)NetworkManager.Singleton;
            if (networkGameManager.IsServer)
            {
                foreach (var item in networkGameManager.mobs)
                {
                    if (networkGameManager.mobs[item.Key].GetComponent<Citizen>() == null)
                        networkGameManager.mobs[item.Key].GetComponent<EnemyController>().EnemyHealth.onDeath += GuardDied;
                    else
                        networkGameManager.mobs[item.Key].GetComponent<EnemyController>().EnemyHealth.onDeath += CitizenDied;
                }
            }

            BossArea.instance.gameObject.SetActive(false);
        }

        private void GuardDied()
        {
            currentDeadGuards++;

            if (currentDeadGuards == minGuardDeath)
            {
                onGuardsDefeated?.Invoke();
            }
        }

        private void CitizenDied()
        {
            currentDeadCitizens++;

            if (currentDeadCitizens == minCitizensDeath)
            {
                onCitizenDefeated?.Invoke();
            }
        }

    }
}
