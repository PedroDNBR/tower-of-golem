using System;

namespace TW.Sandbox.Sim
{
    /// <summary>One sphere of an enemy's body, in the foot-referenced local frame the baker records.</summary>
    public readonly struct HurtboxSphere
    {
        public readonly FixVector3 Offset;
        public readonly Fix64 Radius;

        public HurtboxSphere(FixVector3 offset, Fix64 radius)
        {
            Offset = offset;
            Radius = radius;
        }
    }

    /// <summary>
    /// An enemy's body as a handful of spheres, baked once from the Hitbox-layer colliders already
    /// authored on the prefab.
    ///
    /// Deliberately NOT per-frame, unlike attacks. An attack's hitbox sweeps metres across the arena, so
    /// its position genuinely changes every tick. A body does not: a boss standing and swinging occupies
    /// roughly the same volume throughout, and for a game about rolling into things, the bind pose is
    /// close enough. This keeps the data tiny and the setup a single click - and if a specific boss ever
    /// needs a body that follows its animation, the per-frame machinery already exists to upgrade it.
    /// </summary>
    public sealed class HurtboxSet
    {
        public readonly HurtboxSphere[] Spheres;

        /// <summary>Radius of the single sphere used for broad checks before testing each part.</summary>
        public readonly Fix64 BoundingRadius;

        /// <summary>Height of the bounding sphere's centre above the foot.</summary>
        public readonly Fix64 BoundingHeight;

        /// <summary>
        /// Optional walk-cycle poses: the body sampled at a few points across one stride. Indexed by the
        /// enemy's GaitPhase, so the legs of the hurtbox move with the walk instead of standing still.
        /// Reuses the static Spheres' radii (same colliders); only the offsets change per gait frame.
        /// Null when the body was baked without a gait cycle.
        /// </summary>
        public readonly int GaitFrameCount;
        private readonly FixVector3[] gaitOffsets; // [frame * Spheres.Length + sphere]

        public bool HasGait => GaitFrameCount > 0;

        /// <summary>
        /// Metres this body walks per full gait cycle. Distance-matched: the walk animation and the walk
        /// hurtbox both advance by distanceMoved / StrideLength, so a bigger value cycles the legs SLOWER
        /// for the same move speed. It is a property of this character's walk clip and leg length, not of
        /// its speed - raising MoveSpeed already speeds the animation up on its own (that is what keeps the
        /// feet from sliding), so this only needs changing when the clip itself looks too fast or slow.
        /// Falls back to the global default when a body was baked before this field existed (raw 0).
        /// </summary>
        public readonly Fix64 StrideLength;

        public HurtboxSet(HurtboxSphere[] spheres, int gaitFrameCount = 0, FixVector3[] gaitOffsets = null,
            Fix64 strideLength = default)
        {
            Spheres = spheres ?? Array.Empty<HurtboxSphere>();

            StrideLength = strideLength > Fix64.Zero ? strideLength : SimConfig.StrideLength;

            GaitFrameCount = gaitFrameCount;
            if (gaitFrameCount > 0)
            {
                if (gaitOffsets == null || gaitOffsets.Length != gaitFrameCount * Spheres.Length)
                    throw new ArgumentException("gaitOffsets length mismatch", nameof(gaitOffsets));
                this.gaitOffsets = gaitOffsets;
            }

            // Derive a bounding sphere so the solver can reject distant pairs with one test.
            Fix64 highest = Fix64.Zero;
            Fix64 lowest = Fix64.MaxValue;
            Fix64 widest = Fix64.Zero;

            foreach (HurtboxSphere sphere in Spheres)
            {
                highest = Fix64.Max(highest, sphere.Offset.Y + sphere.Radius);
                lowest = Fix64.Min(lowest, sphere.Offset.Y - sphere.Radius);
                widest = Fix64.Max(widest, sphere.Offset.Flat.Magnitude + sphere.Radius);
            }

            if (Spheres.Length == 0)
            {
                BoundingRadius = Fix64.Zero;
                BoundingHeight = Fix64.Zero;
                return;
            }

            BoundingHeight = (highest + lowest) / SimConfig.Two;

            Fix64 halfHeight = (highest - lowest) / SimConfig.Two;
            BoundingRadius = Fix64.Max(halfHeight, widest);
        }

        /// <summary>
        /// Body sphere <paramref name="sphere"/> at gait <paramref name="phase"/> in [0, 1), blended
        /// between the two nearest baked gait frames so the body flows through the stride rather than
        /// snapping between poses. Cyclic: the last frame blends back to the first.
        /// </summary>
        public FixVector3 GaitOffset(Fix64 phase, int sphere)
        {
            // Scale phase across the cycle. frame index = phase * count, split into whole + fraction.
            Fix64 scaled = phase * Fix64.FromInt(GaitFrameCount);
            int frame = scaled.ToInt();
            Fix64 t = scaled - Fix64.FromInt(frame);

            if (frame >= GaitFrameCount) frame = 0; // phase == ~1
            int next = frame + 1 >= GaitFrameCount ? 0 : frame + 1;

            FixVector3 a = gaitOffsets[frame * Spheres.Length + sphere];
            FixVector3 b = gaitOffsets[next * Spheres.Length + sphere];
            return a + (b - a) * t;
        }
    }

    /// <summary>Hurtbox sets by id. Must be identical on every peer, like the attack library.</summary>
    public sealed class HurtboxLibrary
    {
        private readonly HurtboxSet[] sets;

        public HurtboxLibrary(params HurtboxSet[] sets) => this.sets = sets ?? Array.Empty<HurtboxSet>();

        public HurtboxSet Get(int id) => id < 0 || id >= sets.Length ? null : sets[id];

        public static readonly HurtboxLibrary Empty = new HurtboxLibrary();
    }
}
