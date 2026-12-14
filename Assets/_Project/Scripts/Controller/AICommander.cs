using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    /// <summary>Server-only: picks each enemy's target and caps how many may crowd one player.</summary>
    public class AICommander : MonoBehaviour
    {
        public static AICommander Instance { get; private set; }

        public float checkInterval = 10f;
        public int maxAttackersPerPlayer = 4;

        private readonly List<BaseAI> activeEnemies = new();

        private void Awake()
        {
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer || Instance != null)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start() => StartCoroutine(CoordinateCombatLoop());

        public void Register(BaseAI ai)
        {
            if (ai != null && !activeEnemies.Contains(ai)) activeEnemies.Add(ai);
        }

        public void Unregister(BaseAI ai) => activeEnemies.Remove(ai);

        private IEnumerator CoordinateCombatLoop()
        {
            var wait = new WaitForSeconds(checkInterval);

            while (true)
            {
                yield return wait;
                CoordinateAll();
            }
        }

        private void CoordinateAll()
        {
            activeEnemies.RemoveAll(ai => ai == null);

            foreach (BaseAI ai in activeEnemies)
            {
                PlayerController bestTarget = ai.GetBestTarget();
                if (bestTarget != null) ai.currentPlayerInsight = bestTarget;
            }

            var groups = activeEnemies
                .Where(ai => ai.currentPlayerInsight != null)
                .GroupBy(ai => ai.currentPlayerInsight);

            foreach (var group in groups)
                CoordinateAttackersForPlayer(group.Key, group.ToList());
        }

        private void CoordinateAttackersForPlayer(PlayerController player, List<BaseAI> enemies)
        {
            if (player == null || enemies.Count == 0) return;

            List<BaseAI> byDistance = enemies
                .OrderBy(ai => Vector3.Distance(ai.transform.position, player.transform.position))
                .ToList();

            for (int i = 0; i < byDistance.Count; i++)
            {
                BaseAI ai = byDistance[i];

                if (i < maxAttackersPerPlayer)
                {
                    if (ai.CurrentState != ai.followPlayerState)
                        ai.SwitchState(ai.followPlayerState);
                }
                else if (ai.CurrentState is not CircleAroundPlayerState)
                {
                    ai.SwitchState(ai.StateSet.Get<CircleAroundPlayerState>());
                }
            }
        }
    }
}
