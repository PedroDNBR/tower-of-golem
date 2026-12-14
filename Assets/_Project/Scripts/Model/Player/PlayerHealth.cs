namespace TW
{
    public class PlayerHealth : BaseHealth
    {
        public PlayerController playerController;

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            onDeath += Die;
        }

        private void Die()
        {
            InvokeHealthUpdateCallback();
            playerController.Die();
        }
    }
}
