using System;
using TW.Sandbox.Sim;
using UnityEngine;

namespace TW.Sandbox.Net
{
    /// <summary>
    /// The baked frame data as a Unity asset. Stores Fix64 raw longs, never floats: a float here would
    /// be re-parsed per platform and quietly reintroduce the non-determinism the bake exists to remove.
    /// Produced by AttackBaker (Editor), consumed by <see cref="SimWorld"/>.
    /// </summary>
    [CreateAssetMenu(menuName = "TW/Sandbox/Attack Table")]
    public class AttackTableAsset : ScriptableObject
    {
        [Tooltip("Clip this was baked from; for traceability and rebaking.")]
        public AnimationClip sourceClip;

        [Tooltip("Animator state to CrossFade to when this attack starts. Filled from the clip at bake " +
                 "time; edit if your Animator state is named differently from the clip.")]
        public string stateName;

        [Tooltip("Crossfade time in seconds.")]
        public float blendTime = 0.05f;

        [Tooltip("The clip plays backwards (an Animator state at speed -1). Baked that way; the view plays it so.")]
        public bool reversed;

        /// <summary>
        /// The attack carries its own animation name, the way the live ActionSnapshot.anim did. Keeping
        /// it here rather than in a separate mapping means there is one source of truth: bake a clip and
        /// the attack already knows what to play.
        /// </summary>
        public string ResolveStateName() =>
            !string.IsNullOrEmpty(stateName) ? stateName
            : sourceClip != null ? sourceClip.name
            : null;

        [Tooltip("Sim ticks per second this was sampled at. Must match SimConfig.TicksPerSecond.")]
        public int ticksPerSecond = 60;

        public int frameCount;
        public int sphereCount;

        [Tooltip("Names of the source colliders, in sphere order. Editor readability only.")]
        public string[] sphereNames = Array.Empty<string>();

        /// <summary>Fix64 raw, one per sphere.</summary>
        public long[] radii = Array.Empty<long>();

        /// <summary>Fix64 raw, 3 per entry, indexed [frame * sphereCount + sphere].</summary>
        public long[] offsets = Array.Empty<long>();

        /// <summary>Indexed [frame * sphereCount + sphere].</summary>
        public bool[] live = Array.Empty<bool>();

        /// <summary>Fix64 raw, 3 per frame.</summary>
        public long[] rootDelta = Array.Empty<long>();

        [Tooltip("Per frame: may the attacker turn? Baked from the CanRotate animation events.")]
        public bool[] canRotate = Array.Empty<bool>();

        [Tooltip("Per frame: may the attacker be staggered (interrupted)? Baked from the CanBeStaggered / " +
                 "CannotBeStaggered animation events. Empty = always staggerable.")]
        public bool[] canStagger = Array.Empty<bool>();

        [Header("Body hurtbox (per frame)")]
        [Tooltip("Attacker's body spheres, so its hurtbox follows the swing. 0 = use the static body.")]
        public int hurtboxSphereCount;

        /// <summary>Fix64 raw, one per body sphere.</summary>
        public long[] hurtboxRadii = Array.Empty<long>();

        /// <summary>Fix64 raw, 3 per entry, indexed [frame * hurtboxSphereCount + sphere].</summary>
        public long[] hurtboxOffsets = Array.Empty<long>();

        [Header("Projectile spawns (thrown attacks)")]
        [Tooltip("Frame each projectile leaves, baked from the SpawnAttack animation event.")]
        public int[] spawnFrames = Array.Empty<int>();

        [Tooltip("Projectile kind per spawn, as ProjectileKind (0 Fireball, 1 Rock, 2 Sword, 3 EnemyFireball, 4 FireWave).")]
        public int[] spawnKinds = Array.Empty<int>();

        /// <summary>Fix64 raw, 3 per spawn: muzzle offset in the attacker's foot+facing frame.</summary>
        public long[] spawnOffsets = Array.Empty<long>();

        /// <summary>Fix64 raw, 3 per spawn: launch direction in the attacker's facing frame.</summary>
        public long[] spawnDirs = Array.Empty<long>();

        [Header("Damage and weapon")]
        [Tooltip("Damage per hitbox sphere (Fix64 raw), baked from the collider's DealDamageWhenTriggerEnter. " +
                 "Empty = every sphere uses SimConfig.AttackDamage.")]
        public long[] damages = Array.Empty<long>();
        [Tooltip("Frame the weapon leaves the hand (the boss throws its sword). -1 = never.")]
        public int disarmFrame = -1;
        [Tooltip("Frame the thrown weapon is recalled (DestroyTrackedProjectile). -1 = never.")]
        public int recallFrame = -1;
        [Tooltip("Frame the weapon is back in hand. -1 = never.")]
        public int rearmFrame = -1;
        [Tooltip("Frame the attacker is free again: the live state's exit time into locomotion, where isBusy " +
                 "drops while the clip still blends out for 0.25 s. -1 = the whole clip.")]
        public int endFrame = -1;

        public AttackTable ToRuntime()
        {
            if (ticksPerSecond != SimConfig.TicksPerSecond)
            {
                Debug.LogError(
                    $"{name}: baked at {ticksPerSecond} Hz but the sim runs at {SimConfig.TicksPerSecond} Hz. " +
                    "Every hitbox would be off in time. Rebake.", this);
                return null;
            }

            var runtimeRadii = new Fix64[sphereCount];
            for (int i = 0; i < sphereCount; i++) runtimeRadii[i] = Fix64.FromRaw(radii[i]);

            var runtimeOffsets = new FixVector3[frameCount * sphereCount];
            for (int i = 0; i < runtimeOffsets.Length; i++) runtimeOffsets[i] = ReadVector(offsets, i);

            var runtimeRoot = new FixVector3[frameCount];
            for (int i = 0; i < frameCount; i++) runtimeRoot[i] = ReadVector(rootDelta, i);

            // A table baked before rotation windows existed simply allows turning throughout.
            bool[] rotation = canRotate != null && canRotate.Length == frameCount ? canRotate : null;

            // Likewise, a table baked before stagger windows existed is always staggerable.
            bool[] stagger = canStagger != null && canStagger.Length == frameCount ? canStagger : null;

            // A table baked before per-frame hurtboxes existed just falls back to the static body.
            Fix64[] runtimeHurtboxRadii = null;
            FixVector3[] runtimeHurtboxOffsets = null;
            if (hurtboxSphereCount > 0 &&
                hurtboxRadii.Length == hurtboxSphereCount &&
                hurtboxOffsets.Length == frameCount * hurtboxSphereCount * 3)
            {
                runtimeHurtboxRadii = new Fix64[hurtboxSphereCount];
                for (int i = 0; i < hurtboxSphereCount; i++) runtimeHurtboxRadii[i] = Fix64.FromRaw(hurtboxRadii[i]);

                runtimeHurtboxOffsets = new FixVector3[frameCount * hurtboxSphereCount];
                for (int i = 0; i < runtimeHurtboxOffsets.Length; i++)
                    runtimeHurtboxOffsets[i] = ReadVector(hurtboxOffsets, i);
            }

            // A table baked before spawn events existed just has none.
            int[] runtimeSpawnFrames = null;
            ProjectileKind[] runtimeSpawnKinds = null;
            FixVector3[] runtimeSpawnOffsets = null;
            FixVector3[] runtimeSpawnDirs = null;
            int spawnCount = spawnFrames?.Length ?? 0;
            if (spawnCount > 0 &&
                (spawnKinds?.Length ?? 0) == spawnCount &&
                (spawnOffsets?.Length ?? 0) == spawnCount * 3 &&
                (spawnDirs?.Length ?? 0) == spawnCount * 3)
            {
                runtimeSpawnFrames = spawnFrames;
                runtimeSpawnKinds = new ProjectileKind[spawnCount];
                runtimeSpawnOffsets = new FixVector3[spawnCount];
                runtimeSpawnDirs = new FixVector3[spawnCount];
                for (int i = 0; i < spawnCount; i++)
                {
                    runtimeSpawnKinds[i] = (ProjectileKind)spawnKinds[i];
                    runtimeSpawnOffsets[i] = ReadVector(spawnOffsets, i);
                    runtimeSpawnDirs[i] = ReadVector(spawnDirs, i);
                }
            }

            // A table baked before per-sphere damage existed uses the global AttackDamage everywhere.
            Fix64[] runtimeDamages = null;
            if (damages != null && damages.Length == sphereCount && sphereCount > 0)
            {
                runtimeDamages = new Fix64[sphereCount];
                for (int i = 0; i < sphereCount; i++) runtimeDamages[i] = Fix64.FromRaw(damages[i]);
            }

            return new AttackTable(
                frameCount, runtimeRadii, runtimeOffsets, live, runtimeRoot, rotation,
                runtimeHurtboxRadii, runtimeHurtboxOffsets,
                runtimeSpawnFrames, runtimeSpawnKinds, runtimeSpawnOffsets, runtimeSpawnDirs,
                stagger, runtimeDamages, disarmFrame, recallFrame, rearmFrame, endFrame);
        }

        // --- Decoded accessors for editor preview; float is fine here, this never feeds the sim ---

        public int FrameCount => frameCount;
        public int SphereCount => sphereCount;

        public bool IsLive(int frame, int sphere) =>
            InRange(frame, sphere) && live[frame * sphereCount + sphere];

        public Vector3 LocalOffsetFloat(int frame, int sphere)
        {
            if (!InRange(frame, sphere)) return Vector3.zero;
            int i = frame * sphereCount + sphere;
            return new Vector3(
                Fix64.FromRaw(offsets[i * 3 + 0]).ToFloat(),
                Fix64.FromRaw(offsets[i * 3 + 1]).ToFloat(),
                Fix64.FromRaw(offsets[i * 3 + 2]).ToFloat());
        }

        public float RadiusFloat(int sphere) =>
            sphere >= 0 && sphere < sphereCount ? Fix64.FromRaw(radii[sphere]).ToFloat() : 0f;

        private bool InRange(int frame, int sphere) =>
            frame >= 0 && frame < frameCount && sphere >= 0 && sphere < sphereCount;

        private static FixVector3 ReadVector(long[] source, int index) =>
            new FixVector3(
                Fix64.FromRaw(source[index * 3 + 0]),
                Fix64.FromRaw(source[index * 3 + 1]),
                Fix64.FromRaw(source[index * 3 + 2]));

        public static AttackLibrary BuildLibrary(AttackTableAsset[] assets)
        {
            if (assets == null || assets.Length == 0) return AttackLibrary.Empty;

            var tables = new AttackTable[assets.Length];
            for (int i = 0; i < assets.Length; i++)
                tables[i] = assets[i] != null ? assets[i].ToRuntime() : null;

            return new AttackLibrary(tables);
        }
    }
}
