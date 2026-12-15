using System;
using TW.Sandbox.Sim;
using UnityEngine;

namespace TW.Sandbox.Net
{
    /// <summary>
    /// One enemy to place at startup, authored in the inspector.
    ///
    /// This is an authoring boundary, so floats are fine here: every peer reads the same serialized
    /// values out of the same scene asset and converts them once. What must never happen is two peers
    /// spawning different layouts - see SandboxSimRunner's layout fingerprint, which turns that from a
    /// silent desync into a logged error.
    /// </summary>
    [Serializable]
    public struct EnemySpawnConfig
    {
        public EnemyArchetypeKind kind;

        [Tooltip("Ground position in metres (x, z). Height is taken from the enemy radius.")]
        public Vector2 position;

        [Tooltip("Index into the runner's Hurtbox Sets, or -1 for a plain sphere body.")]
        public int hurtboxId;

        [Tooltip("Authored moveset (attacks + how it picks them). Overrides the built-in archetype for this " +
                 "kind; its attacks join the runner's attack library automatically.")]
        public EnemyMovesetAsset moveset;

        public FixVector3 ToSimPosition() => new FixVector3(
            Fix64.FromFloat(position.x),
            SimConfig.EnemyRadius,
            Fix64.FromFloat(position.y));

        /// <summary>Order-sensitive fingerprint, so a mismatched layout is detectable across peers.</summary>
        public int Fingerprint() =>
            ((byte)kind * 397) ^ position.x.GetHashCode() ^ (position.y.GetHashCode() * 31) ^ (hurtboxId * 7919) ^
            (moveset != null ? StableHash(moveset.name) * 104729 : 0);

        /// <summary>String.GetHashCode is randomised per process; this one is the same on every peer.</summary>
        private static int StableHash(string text)
        {
            unchecked
            {
                int hash = 23;
                foreach (char c in text) hash = hash * 31 + c;
                return hash;
            }
        }

        public static EnemyArchetype ArchetypeFor(EnemyArchetypeKind kind) => kind switch
        {
            EnemyArchetypeKind.Dog => EnemyArchetype.Dog,
            EnemyArchetypeKind.Ranged => EnemyArchetype.Ranged,
            EnemyArchetypeKind.Citizen => EnemyArchetype.Citizen,
            EnemyArchetypeKind.FireGuardian => EnemyArchetype.FireGuardian,
            _ => EnemyArchetype.Melee,
        };
    }
}
