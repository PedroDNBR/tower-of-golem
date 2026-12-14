using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace TW
{
    public class PlayerUI : BaseUI
    {
        private const float BossUIRetryDelay = .1f;

        [Header("Player Stats")]
        [SerializeField]
        private Slider healthSlider;

        [SerializeField]
        private Slider staminaSlider;

        [Header("Boss Stats")]
        [SerializeField]
        private TextMeshProUGUI bossNameText;

        [SerializeField]
        private Slider bossHealthSlider;

        [SerializeField]
        private Transform bossHUD;

        [SerializeField]
        private Transform deathScreen;

        public Transform BossHUD { get => bossHUD; }
        public TextMeshProUGUI BossNameText { get => bossNameText; }
        public Slider BossHealthSlider { get => bossHealthSlider; }

        public PlayerController playerController;

        /// <summary>The boss lives in the arena scene or the dedicated bossfight scene, whichever is loaded.</summary>
        private EnemyController CurrentBoss =>
            BossFightController.Instance != null
                ? BossFightController.Instance.boss
                : BossArea.instance != null ? BossArea.instance.boss : null;

        protected override void Start()
        {
            base.Start();
            playerController.PlayerHealth.onDeath += ShowDeathScreen;
        }

        private void ShowDeathScreen() => deathScreen.gameObject.SetActive(true);

        public void HealthValueToSliderValue(float current, float max) =>
            UIUtils.ConvertToSliderValue(healthSlider, current, max);

        public void StaminaTimeToSliderValue(float current, float max) =>
            UIUtils.ConvertToSliderValue(staminaSlider, current, max);

        public void SetBossUIInPlayerVisible(bool isVisible)
        {
            if (!GetComponent<NetworkObject>().IsLocalPlayer) return;

            EnemyController boss = CurrentBoss;
            if (playerController == null || boss == null) return;

            boss.EnemyUI.EnemyHealthSlider = bossHealthSlider;
            boss.EnemyUI.EnemyHUD = bossHUD;
            boss.EnemyUI.EnemyNameText = bossNameText;
            boss.EnemyUI.SetEnemyStats(boss);

            if (!isVisible)
            {
                boss.UnsetHealthListener();
                boss.EnemyUI.SetEnemyStatsVisible(false);
                return;
            }

            boss.SetHealthListener();
            boss.SetHealthValuesInSlider();
            boss.EnemyHealth.InvokeHealthUpdateCallback();
            EnableEnemyUI();
        }

        /// <summary>Health replicates a frame or two after the boss spawns; wait for it before showing the bar.</summary>
        private void EnableEnemyUI()
        {
            EnemyController boss = CurrentBoss;
            if (boss == null) return;

            if (boss.EnemyHealth.Health <= 0)
            {
                Invoke(nameof(EnableEnemyUI), BossUIRetryDelay);
                return;
            }

            boss.EnemyUI.SetEnemyStatsVisible(true);
        }
    }
}
