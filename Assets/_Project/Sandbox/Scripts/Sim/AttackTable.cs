using System;

namespace TW.Sandbox.Sim
{
    /// <summary>
    /// Frame data for one attack: where its hitboxes are on every tick, whether they are live, and how
    /// far the root moves. Baked from the animation at import time, so the sim never reads a bone.
    ///
    /// The Animator still plays the attack, but purely as decoration. It may blend, drift, run at any
    /// frame rate, and differ between machines - none of that reaches gameplay any more.
    /// </summary>
    public sealed class AttackTable
    {
        public readonly int FrameCount;
        public readonly int SphereCount;

        /// <summary>Radius per sphere; constant for the whole attack.</summary>
        private readonly Fix64[] radii;

        /// <summary>Local offsets, indexed [frame * SphereCount + sphere].</summary>
        private readonly FixVector3[] offsets;

        /// <summary>Live flags, indexed [frame * SphereCount + sphere], from the animation events.</summary>
        private readonly bool[] live;

        /// <summary>Root motion displacement for each frame, in local space.</summary>
        private readonly FixVector3[] rootDelta;

        /// <summary>
        /// Per frame: may the attacker still turn? Baked from the CanRotate animation events, so the
        /// windows the animator authored ("you may adjust aim here, you are committed there") are
        /// gameplay, not a hint. Null means always allowed.
        /// </summary>
        private readonly bool[] canRotate;

        /// <summary>
        /// The attacker's BODY, per frame, so its hurtbox follows the swing instead of sitting in its
        /// idle pose while it lunges. Same deal as the hitboxes but with no live window - the body can
        /// always be hit - and read by the ram/block collision, not by damage dealing.
        /// Empty when the attack was baked without a body.
        /// </summary>
        public readonly int HurtboxSphereCount;
        private readonly Fix64[] hurtboxRadii;
        private readonly FixVector3[] hurtboxOffsets; // [frame * HurtboxSphereCount + sphere]

        public bool HasHurtbox => HurtboxSphereCount > 0;

        /// <summary>
        /// Projectiles this attack throws, and the exact frame each leaves. Baked from the SpawnAttack
        /// animation event (the live EnemyAttackSpawner target), so the boss's thrown sword is a pure
        /// function of (attack, frame, attacker foot+facing) - deterministic and client-predicted, exactly
        /// like the melee hitboxes. Offset and direction are in the attacker's foot-referenced, yaw-aligned
        /// frame, the same space the hitbox offsets use. Empty for an attack that spawns nothing.
        /// </summary>
        public readonly int SpawnCount;
        private readonly int[] spawnFrames;
        private readonly ProjectileKind[] spawnKinds;
        private readonly FixVector3[] spawnOffsets;
        private readonly FixVector3[] spawnDirs;

        public int SpawnFrame(int i) => spawnFrames[i];
        public ProjectileKind SpawnKind(int i) => spawnKinds[i];
        public FixVector3 SpawnOffset(int i) => spawnOffsets[i];
        public FixVector3 SpawnDir(int i) => spawnDirs[i];

        /// <summary>
        /// Per frame: may the attacker be STAGGERED (interrupted) if hit hard enough? Baked from the
        /// CanBeStaggered / CannotBeStaggered animation events, the same way CanRotate is - so the armor
        /// windows the animator authored ("committed swing, no flinching here") are gameplay. Mirrors the
        /// live EnemyHealth.canBeStaggerd, which those events toggle; default true, like the live field.
        /// Null means always staggerable. The interrupt itself (poise threshold) is a sim behaviour that
        /// reads this - added with the boss combat, not here.
        /// </summary>
        private readonly bool[] canStagger;

        /// <summary>Whether a hit on this frame may stagger the attacker. Defaults to true (staggerable).</summary>
        public bool CanStagger(int frame) =>
            canStagger == null || IsFinished(frame) || canStagger[frame];

        public AttackTable(
            int frameCount, Fix64[] radii, FixVector3[] offsets, bool[] live, FixVector3[] rootDelta,
            bool[] canRotate = null, Fix64[] hurtboxRadii = null, FixVector3[] hurtboxOffsets = null,
            int[] spawnFrames = null, ProjectileKind[] spawnKinds = null,
            FixVector3[] spawnOffsets = null, FixVector3[] spawnDirs = null,
            bool[] canStagger = null, Fix64[] damages = null,
            int disarmFrame = -1, int recallFrame = -1, int rearmFrame = -1, int endFrame = -1)
        {
            if (frameCount <= 0) throw new ArgumentOutOfRangeException(nameof(frameCount));

            FrameCount = frameCount;
            EndFrame = endFrame > 0 && endFrame < frameCount ? endFrame : frameCount;
            SphereCount = radii.Length;

            int expected = frameCount * SphereCount;
            if (offsets.Length != expected) throw new ArgumentException("offsets length mismatch", nameof(offsets));
            if (live.Length != expected) throw new ArgumentException("live length mismatch", nameof(live));
            if (rootDelta.Length != frameCount) throw new ArgumentException("rootDelta length mismatch", nameof(rootDelta));
            if (canRotate != null && canRotate.Length != frameCount)
                throw new ArgumentException("canRotate length mismatch", nameof(canRotate));
            if (canStagger != null && canStagger.Length != frameCount)
                throw new ArgumentException("canStagger length mismatch", nameof(canStagger));

            this.radii = radii;
            this.offsets = offsets;
            this.live = live;
            this.rootDelta = rootDelta;
            this.canRotate = canRotate;
            this.canStagger = canStagger;

            if (damages != null && damages.Length != SphereCount)
                throw new ArgumentException("damages length mismatch", nameof(damages));
            this.damages = damages;
            DisarmFrame = disarmFrame;
            RecallFrame = recallFrame;
            RearmFrame = rearmFrame;

            // A hit window opens on a frame where something is live and nothing was the frame before. The
            // live game re-enables the damage collider for each window, so OnTriggerEnter fires again and a
            // two-window swing (UpToDownSlash) can land twice; the sim mirrors that by clearing the attack's
            // hit mask at each opening.
            windowOpens = new bool[frameCount];
            bool wasLive = false;
            for (int f = 0; f < frameCount; f++)
            {
                bool anyLive = false;
                for (int sphere = 0; sphere < SphereCount && !anyLive; sphere++) anyLive = live[f * SphereCount + sphere];
                windowOpens[f] = anyLive && !wasLive;
                wasLive = anyLive;
            }

            HurtboxSphereCount = hurtboxRadii?.Length ?? 0;
            if (HurtboxSphereCount > 0)
            {
                int expectedHurtbox = frameCount * HurtboxSphereCount;
                if (hurtboxOffsets == null || hurtboxOffsets.Length != expectedHurtbox)
                    throw new ArgumentException("hurtboxOffsets length mismatch", nameof(hurtboxOffsets));

                this.hurtboxRadii = hurtboxRadii;
                this.hurtboxOffsets = hurtboxOffsets;
            }

            SpawnCount = spawnFrames?.Length ?? 0;
            if (SpawnCount > 0)
            {
                if ((spawnKinds?.Length ?? 0) != SpawnCount ||
                    (spawnOffsets?.Length ?? 0) != SpawnCount ||
                    (spawnDirs?.Length ?? 0) != SpawnCount)
                    throw new ArgumentException("spawn arrays length mismatch", nameof(spawnFrames));

                this.spawnFrames = spawnFrames;
                this.spawnKinds = spawnKinds;
                this.spawnOffsets = spawnOffsets;
                this.spawnDirs = spawnDirs;
            }
        }

        private readonly Fix64[] damages;
        private readonly bool[] windowOpens;

        /// <summary>Damage this hitbox sphere deals, baked from its live DealDamageWhenTriggerEnter; 0 = unset.</summary>
        public Fix64 Damage(int sphere) => damages == null ? Fix64.Zero : damages[sphere];

        /// <summary>True on the first frame of each hit window (see the constructor).</summary>
        public bool OpensHitWindow(int frame) => !IsFinished(frame) && windowOpens[frame];

        /// <summary>
        /// Frames the attacker's weapon leaves its hand, its thrown blade is recalled, and the weapon is back
        /// (baked from the DisableGameObject / DestroyTrackedProjectile / EnableGameObject events on the
        /// weapon mesh). -1 = this attack does not do it.
        /// </summary>
        public readonly int DisarmFrame, RecallFrame, RearmFrame;

        public FixVector3 HurtboxOffset(int frame, int sphere) => hurtboxOffsets[frame * HurtboxSphereCount + sphere];

        public Fix64 HurtboxRadius(int sphere) => hurtboxRadii[sphere];

        /// <summary>Whether the attacker may turn on this frame. Defaults to true, matching the live AnimatorController.</summary>
        public bool CanRotate(int frame) =>
            canRotate == null || IsFinished(frame) || canRotate[frame];

        /// <summary>
        /// The attack is over at EndFrame, not at the end of the clip: the live boss's attack states exit
        /// into locomotion at exitTime = 1 - 0.25 s / length, and that transition's start is where isBusy
        /// drops (root motion off, recovery ticking, free to walk and pick again). The view plays the clip's
        /// last 0.25 s as the blend out, exactly as the Animator does.
        /// </summary>
        public readonly int EndFrame;

        public bool IsFinished(int frame) => frame < 0 || frame >= EndFrame;

        public bool IsLive(int frame, int sphere) =>
            !IsFinished(frame) && live[frame * SphereCount + sphere];

        public FixVector3 LocalOffset(int frame, int sphere) => offsets[frame * SphereCount + sphere];

        public Fix64 Radius(int sphere) => radii[sphere];

        /// <summary>Root displacement for this frame, in the attacker's local space.</summary>
        public FixVector3 RootDelta(int frame) => IsFinished(frame) ? FixVector3.Zero : rootDelta[frame];
    }

    /// <summary>Attack tables, indexed by id. Must be built identically on every peer.</summary>
    public sealed class AttackLibrary
    {
        private readonly AttackTable[] tables;

        public AttackLibrary(params AttackTable[] tables) => this.tables = tables ?? Array.Empty<AttackTable>();

        public int Count => tables.Length;

        public AttackTable Get(int attackId) =>
            attackId < 0 || attackId >= tables.Length ? null : tables[attackId];

        public static readonly AttackLibrary Empty = new AttackLibrary();
    }
}
