using System;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class BossArea : PlayerInAreaCounter
    {
        private const float InactiveAreaScale = .7f;

        [SerializeField]
        public EnemyController boss;

        [SerializeField]
        private string bossFightSceneName;

        public static BossArea instance;

        public BossArea() { instance = this; }

        public Action onBossSpawned;
        public Action onBossKilled;

        public Vector3 startScale;

        private void OnEnable() => enabled = NetworkManager.Singleton.IsServer;

        private void Start()
        {
            startScale = transform.localScale;
            transform.localScale *= InactiveAreaScale;
        }

        private void OnTriggerEnter(Collider other)
        {
            PlayerController player = other.gameObject.GetComponentInParent<PlayerController>();
            if (player == null) return;

            AddPlayerToArea(player);
        }

        private void OnTriggerExit(Collider other)
        {
            PlayerController player = other.gameObject.GetComponentInParent<PlayerController>();
            if (player == null) return;

            RemovePlayerFromArea(player);
        }

        protected override void AllPlayersInArena()
        {
            if (!NetworkManager.Singleton.IsServer || boss != null) return;

            NetworkManager.Singleton.SceneManager.LoadScene(
                bossFightSceneName, UnityEngine.SceneManagement.LoadSceneMode.Single);
        }
    }
}
