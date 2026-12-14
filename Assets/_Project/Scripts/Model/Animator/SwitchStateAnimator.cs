using UnityEngine;

namespace TW
{
    /// <summary>Target of the "SwitchAIState" animation event; the event argument is a state name.</summary>
    public class SwitchStateAnimator : MonoBehaviour
    {
        protected EnemyController enemyController;

        public EnemyController EnemyController
        {
            get => enemyController;
            set => enemyController = value;
        }

        public void SwitchAIState(string state)
        {
            if (!NetworkGameManager.Singleton.IsServer || enemyController == null) return;

            BaseAI baseAI = enemyController.BaseAI;
            IAIState newState = baseAI.StateSet.GetByName(state);

            if (newState == null)
            {
                Debug.LogWarning($"Unknown AI state '{state}' requested by animation event", this);
                return;
            }

            baseAI.SwitchState(newState);
        }
    }
}
