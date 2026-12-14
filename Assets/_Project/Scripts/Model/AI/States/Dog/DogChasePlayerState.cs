namespace TW
{
    public class DogChasePlayerState : FollowPlayerState
    {
        private const float ChaseSpeedMultiplier = 3.7f;

        private float cachedSpeed;
        private bool spedUp;

        public override void Enter(BaseAI baseAI)
        {
            base.Enter(baseAI);

            cachedSpeed = baseAI.walkSpeed;
            baseAI.walkSpeed *= ChaseSpeedMultiplier;
            spedUp = true;

            if (AICommander.Instance != null)
                AICommander.Instance.Register(baseAI);
        }

        public override void Exit(BaseAI baseAI)
        {
            base.Exit(baseAI);

            if (!spedUp) return;
            baseAI.walkSpeed = cachedSpeed;
            spedUp = false;
        }
    }
}
