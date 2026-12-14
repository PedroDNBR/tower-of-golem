namespace TW
{
    public class UnarmedState : IAIState
    {
        private const string RecoverWeaponAnim = "RecoverWeapon";

        public void Enter(BaseAI baseAI) => TryRecoverWeapon(baseAI);

        public void Execute(BaseAI baseAI)
        {
            if (baseAI is not Boss boss) return;

            if (!boss.AreAllWeaponsAreDisabled())
            {
                baseAI.SwitchState(baseAI.followPlayerState);
                return;
            }

            TryRecoverWeapon(baseAI);
        }

        public void Exit(BaseAI baseAI) { }

        private static void TryRecoverWeapon(BaseAI baseAI)
        {
            if (baseAI is not Boss boss) return;

            if (baseAI.enemyController.AnimatorController.GetIsBusyBool() ||
                baseAI.actionFlag ||
                !boss.AreAllWeaponsAreDisabled())
                return;

            baseAI.enemyController.AnimatorController.PlayTargetAnimation(RecoverWeaponAnim);
        }
    }
}
