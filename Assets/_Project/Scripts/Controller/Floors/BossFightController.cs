using System;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class BossFightController : MonoBehaviour
    {
        public static BossFightController Instance;

        [SerializeField]
        public EnemyController boss;

        [SerializeField]
        private GameObject bossPrefab;
        [SerializeField]
        private Transform spawnPoint;

        public Action onBossSpawned;
        public Action onBossKilled;

        [SerializeField] SpawnNetworkPlayers playerSpawner;

        private void Awake()
        {
            Instance = this;
        }

        // Start is called before the first frame update
        void Start()
        {
            playerSpawner.OnSpawnedPlayers += SpawnBoss;
        }

        private void SpawnBoss()
        {
            if (((NetworkGameManager)NetworkManager.Singleton).IsServer && boss == null)
            {
                GameObject spawnedBoss = ((NetworkGameManager)NetworkManager.Singleton).SpawnMob(bossPrefab, spawnPoint);
                boss = spawnedBoss.GetComponent<EnemyController>();
                boss.gameObject.SetActive(true);
                boss.enabled = true;
                boss.BaseAI.enabled = true;
                onBossSpawned?.Invoke();
                boss.GetComponent<EnemyHealth>().onDeath += BossKilled;
            }

            foreach (var player in ((NetworkGameManager)NetworkManager.Singleton).players)
            {
                PlayerController playerController = player.Value.GetComponentInChildren<PlayerController>();
                Debug.Log("Set Players UI and movement");
                Debug.Log(player.Value);
                Debug.Log(playerController);
                if (playerController != null)
                {
                    playerController.PlayerUI.SetBossUIInPlayerVisible(true);
                    playerController.PlayerMovement.isRoundScenario = false;
                    playerController.PlayerCamera.isRoundScenario = false;
                }
            }
        }

        private void BossKilled()
        {
            onBossKilled?.Invoke();
            ChangeSceneToVictoryServerRpc();
        }

        [ServerRpc(RequireOwnership = false)]
        private void ChangeSceneToVictoryServerRpc()
        {
            NetworkManager.Singleton.SceneManager.LoadScene("YouWin", UnityEngine.SceneManagement.LoadSceneMode.Single);
        }
    }
}
