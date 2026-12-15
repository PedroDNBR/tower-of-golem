using System;
using TW.Sandbox.Sim;
using UnityEngine;

namespace TW.Sandbox.Net
{
    /// <summary>
    /// An enemy's whole fighting style, authored as data: which baked attacks it has and how it picks among
    /// them - the live BaseAI's ActionSnapshots (score, recovery, distance and angle windows) plus its walk
    /// speed and sight. "TW > Sandbox > Bake FireGuardian Moveset" fills one in from the live boss prefab.
    ///
    /// Config, not state: read ONCE into an EnemyArchetype when the world is built, like every other sandbox
    /// asset, and as identical across peers as a compiled constant (same build, same assets).
    /// </summary>
    [CreateAssetMenu(menuName = "TW/Sandbox/Enemy Moveset")]
    public class EnemyMovesetAsset : ScriptableObject
    {
        [Serializable]
        public struct Move
        {
            [Tooltip("Readability only (the live ActionSnapshot / Animator state name).")]
            public string name;

            [Tooltip("The baked attack this move plays.")]
            public AttackTableAsset attack;

            [Tooltip("Weight in the weighted-random pick (ActionSnapshot.score). 0 never picks it.")]
            [Min(0)] public int score;

            [Tooltip("Seconds after the attack ENDS before the next pick (ActionSnapshot.recoveryTime). The " +
                     "enemy keeps walking at its target meanwhile.")]
            [Min(0f)] public float recoverySeconds;

            [Tooltip("Flat distance to the target, in metres, this move may be picked at.")]
            [Min(0f)] public float minDistance;
            [Min(0f)] public float maxDistance;

            [Tooltip("Angle between the enemy's facing and the target, in degrees, this move may be picked at. " +
                     "The angle is unsigned (0..180), so a negative min means no lower bound.")]
            public float minAngle;
            public float maxAngle;
        }

        public Move[] moves = Array.Empty<Move>();

        [Tooltip("Played whenever the enemy is unarmed (threw its weapon and never got it back), like the live " +
                 "UnarmedState's RecoverWeapon. Empty = none.")]
        public AttackTableAsset recoverWeapon;

        [Header("Locomotion and senses")]
        [Tooltip("Walking speed, m/s (the live NavMeshAgent speed / BaseAI.walkSpeed).")]
        [Min(0f)] public float walkSpeed = 2f;

        [Tooltip("Distance at which it first notices a player (the live maxSightRangeRadius).")]
        [Min(0f)] public float sightRange = 10f;

        [Tooltip("How close it walks up to its target before stopping (the live stoppingDistance).")]
        [Min(0f)] public float stoppingDistance;

        [Tooltip("Re-pick the target every 3 s by threat (damage dealt, recency, proximity), like the live Boss.")]
        public bool threatRetarget = true;

        /// <summary>
        /// The runtime archetype. attackIdOf maps a table asset to its id in the runner's attack library (-1
        /// if missing; such a move is dropped, with a warning, rather than playing the wrong attack).
        /// </summary>
        public EnemyArchetype ToRuntime(EnemyArchetypeKind kind, Func<AttackTableAsset, int> attackIdOf)
        {
            var options = new System.Collections.Generic.List<AttackOption>(moves.Length);

            foreach (Move move in moves)
            {
                int id = move.attack != null ? attackIdOf(move.attack) : -1;
                if (id < 0)
                {
                    Debug.LogWarning($"[Sandbox] {name}: move '{move.name}' has no attack in the runner's library; skipped.", this);
                    continue;
                }

                // An unsigned angle window: anything at or past 180 (or a negative min) is no bound at all.
                bool hasAngle = move.maxAngle < 180f || move.minAngle > 0f;

                options.Add(new AttackOption
                {
                    AttackId = id,
                    MinRange = Fix64.FromFloat(move.minDistance),
                    MaxRange = Fix64.FromFloat(move.maxDistance),
                    CooldownTicks = Mathf.Max(0, Mathf.RoundToInt(move.recoverySeconds * SimConfig.TicksPerSecond)),
                    Score = move.score,
                    HasAngleWindow = hasAngle,
                    MaxAngleCos = FixAngles.CosDegrees(Fix64.FromFloat(Mathf.Clamp(move.maxAngle, 0f, 180f))),
                    MinAngleCos = FixAngles.CosDegrees(Fix64.FromFloat(Mathf.Clamp(move.minAngle, 0f, 180f))),
                });
            }

            return new EnemyArchetype
            {
                Kind = kind,
                MoveSpeed = Fix64.FromFloat(walkSpeed),
                SightRange = Fix64.FromFloat(sightRange),
                PreferredRange = Fix64.FromFloat(stoppingDistance),
                Moveset = options.ToArray(),
                WeightedMoveset = true,
                KeepsTarget = true,
                ThreatRetarget = threatRetarget,
                RecoverWeaponAttackId = recoverWeapon != null ? attackIdOf(recoverWeapon) : -1,
            };
        }
    }
}
