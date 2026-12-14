namespace TW
{
    public class BossHealth : EnemyHealth
    {
        private const float HealthPerExtraPlayer = .8f;

        protected override void Start()
        {
            InitOnHealthChangedAction();
            if (!IsServer) return;

            maxHealth.Value *= ScaleWithPlayerCount(HealthPerExtraPlayer);
            health.Value = maxHealth.Value;
        }
    }
}
