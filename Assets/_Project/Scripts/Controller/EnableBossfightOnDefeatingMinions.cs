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

        public CallLevelDirectorStep callGuardLevelDirectorStep;

        public CallLevelDirectorStep callCitizenLevelDirectorStep;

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
                    if(networkGameManager.mobs[item.Key].GetComponent<Citizen>() == null)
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

            Debug.Log($"currentDeadGuards {currentDeadGuards} minGuardDeath {minGuardDeath}");
            if(currentDeadGuards == minGuardDeath)
            {
                callGuardLevelDirectorStep.CallStep();
            }
        }

        private void CitizenDied()
        {
            currentDeadCitizens++;

            Debug.Log($"currentDeadCitizens {currentDeadCitizens} minCitizensDeath {minCitizensDeath}");
            if (currentDeadCitizens == minCitizensDeath)
            {
                Debug.Log($"CitizenDied CallStep");
                callCitizenLevelDirectorStep.CallStep();
            }
        }
    }
}
