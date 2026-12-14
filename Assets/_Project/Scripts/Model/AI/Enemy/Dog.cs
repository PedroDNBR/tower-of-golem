namespace TW
{
    public class Dog : BaseAI
    {
        private const float ChaseAnimationBoost = 2f;

        public override void Init()
        {
            base.Init();
            SwitchState(StateSet.Get<EnemyRoamingState>());
            enemyController.EnemyHealth.onDeath += UnregisterFromCommander;
        }

        protected override void SetFollowPlayerState() => followPlayerState = StateSet.Get<DogChasePlayerState>();

        protected override float ForwardAnimationMultiplier =>
            currentState is DogChasePlayerState ? ChaseAnimationBoost : 1f;

        private void UnregisterFromCommander()
        {
            if (AICommander.Instance != null) AICommander.Instance.Unregister(this);
        }
    }
}
