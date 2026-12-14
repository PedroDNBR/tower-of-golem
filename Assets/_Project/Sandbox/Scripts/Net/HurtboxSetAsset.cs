using System;
using TW.Sandbox.Sim;
using UnityEngine;

namespace TW.Sandbox.Net
{
    /// <summary>
    /// An enemy's body, baked once from the Hitbox-layer colliders on its prefab. Fix64 raw longs, never
    /// floats, for the same reason the attack tables are: a float here would be re-parsed per platform.
    /// </summary>
    [CreateAssetMenu(menuName = "TW/Sandbox/Hurtbox Set")]
    public class HurtboxSetAsset : ScriptableObject
    {
        [Tooltip("Prefab this was baked from; for traceability and rebaking.")]
        public GameObject sourcePrefab;

        [Tooltip("Names of the source colliders, in order. Editor readability only.")]
        public string[] sphereNames = Array.Empty<string>();

        /// <summary>Fix64 raw, 3 per sphere: offset from the foot, in the yaw-aligned local frame.</summary>
        public long[] offsets = Array.Empty<long>();

        /// <summary>Fix64 raw, one per sphere.</summary>
        public long[] radii = Array.Empty<long>();

        [Header("Locomotion")]
        [Tooltip("Metres walked per full walk-cycle loop. Bigger = the legs cycle SLOWER for the same move " +
                 "speed, so raise this when the walk animation looks too fast (lower it if the feet slide). " +
                 "It matches the animation to the movement; it is not a speed setting. Editable here without " +
                 "rebaking. 0 falls back to the global default.")]
        [Min(0f)]
        public float strideLength = 2f;

        [Header("Gait cycle (optional)")]
        [Tooltip("Poses across one walk cycle, so the body follows the stride. 0 = still body only.")]
        public int gaitFrameCount;

        /// <summary>Fix64 raw, 3 per entry, indexed [frame * sphereCount + sphere].</summary>
        public long[] gaitOffsets = Array.Empty<long>();

        public int SphereCount => radii.Length;

        public Vector3 OffsetFloat(int i) => new Vector3(
            Fix64.FromRaw(offsets[i * 3 + 0]).ToFloat(),
            Fix64.FromRaw(offsets[i * 3 + 1]).ToFloat(),
            Fix64.FromRaw(offsets[i * 3 + 2]).ToFloat());

        public float RadiusFloat(int i) => Fix64.FromRaw(radii[i]).ToFloat();

        public HurtboxSet ToRuntime()
        {
            var spheres = new HurtboxSphere[SphereCount];

            for (int i = 0; i < spheres.Length; i++)
            {
                spheres[i] = new HurtboxSphere(
                    new FixVector3(
                        Fix64.FromRaw(offsets[i * 3 + 0]),
                        Fix64.FromRaw(offsets[i * 3 + 1]),
                        Fix64.FromRaw(offsets[i * 3 + 2])),
                    Fix64.FromRaw(radii[i]));
            }

            // A body baked before gait cycles existed just uses the still pose.
            FixVector3[] runtimeGait = null;
            if (gaitFrameCount > 0 && gaitOffsets.Length == gaitFrameCount * SphereCount * 3)
            {
                runtimeGait = new FixVector3[gaitFrameCount * SphereCount];
                for (int i = 0; i < runtimeGait.Length; i++)
                    runtimeGait[i] = new FixVector3(
                        Fix64.FromRaw(gaitOffsets[i * 3 + 0]),
                        Fix64.FromRaw(gaitOffsets[i * 3 + 1]),
                        Fix64.FromRaw(gaitOffsets[i * 3 + 2]));
            }

            return new HurtboxSet(spheres, runtimeGait != null ? gaitFrameCount : 0, runtimeGait,
                Fix64.FromFloat(strideLength));
        }

        public static HurtboxLibrary BuildLibrary(HurtboxSetAsset[] assets)
        {
            if (assets == null || assets.Length == 0) return HurtboxLibrary.Empty;

            var sets = new HurtboxSet[assets.Length];
            for (int i = 0; i < assets.Length; i++)
                sets[i] = assets[i] != null ? assets[i].ToRuntime() : null;

            return new HurtboxLibrary(sets);
        }
    }
}
