using System;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class BossFightController : MonoBehaviour
    {
        private const string VictorySceneName = "YouWin";

        public static BossFightController Instance;

        [SerializeField]
        public EnemyController boss;

        [SerializeField]
        private GameObject bossPrefab;
        [SerializeField]
        private Transform spawnPoint;

        [SerializeField] SpawnNetworkPlayers playerSpawner;

        public Action onBossSpawned;
        public Action onBossKilled;

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start() => playerSpawner.OnSpawnedPlayers += SpawnBoss;

        private void SpawnBoss()
        {
            if (NetworkManager.Singleton.IsServer && boss == null) SpawnBossOnServer();

            foreach (var player in ((NetworkGameManager)NetworkManager.Singleton).players)
            {
                PlayerController playerController = player.Value.GetComponentInChildren<PlayerController>();
                if (playerController == null) continue;

                playerController.PlayerUI.SetBossUIInPlayerVisible(true);

                // The bossfight arena is flat, unlike the round tower floors.
                playerController.PlayerMovement.isRoundScenario = false;
                playerController.PlayerCamera.isRoundScenario = false;
            }
        }

        private void SpawnBossOnServer()
        {
            GameObject spawnedBoss = ((NetworkGameManager)NetworkManager.Singleton).SpawnMob(bossPrefab, spawnPoint);
            if (spawnedBoss == null) return;

            boss = spawnedBoss.GetComponent<EnemyController>();
            boss.gameObject.SetActive(true);
            boss.enabled = true;
            boss.BaseAI.enabled = true;

            onBossSpawned?.Invoke();
            boss.GetComponent<EnemyHealth>().onDeath += BossKilled;
        }

        private void BossKilled()
        {
            onBossKilled?.Invoke();

            // onDeath fires on every peer, but only the server may drive a networked scene load.
            if (!NetworkManager.Singleton.IsServer) return;

            NetworkManager.Singleton.SceneManager.LoadScene(
                VictorySceneName, UnityEngine.SceneManagement.LoadSceneMode.Single);
        }
    }
}
