namespace TW
{
    public class Ranged : BaseAI
    {
        public override void Init()
        {
            base.Init();
            SwitchState(StateSet.Get<EnemyRoamingState>());
        }
    }
}
