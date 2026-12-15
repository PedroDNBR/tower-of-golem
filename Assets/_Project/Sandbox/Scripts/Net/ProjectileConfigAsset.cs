using System.Collections.Generic;
using TW.Sandbox.Sim;
using UnityEngine;

namespace TW.Sandbox.Net
{
    /// <summary>
    /// One projectile, authored in one place: what the simulation collides with AND what the view draws.
    ///
    /// Keeping them together is the whole point. The blade's gameplay length and its drawn length used to
    /// be two separate values - a constant in code and a field on the view - and when they drifted apart the
    /// sword collided where the picture did not show it. In one asset they cannot disagree.
    ///
    /// This is config, not state: it is read ONCE at load into a plain struct (ProjectileConfig), so nothing
    /// per-tick ever touches a ScriptableObject. And it is as deterministic as a compiled constant, because
    /// every peer runs a build carrying the same assets - exactly how the attack tables, the hurtboxes and
    /// the level's whole collision mesh already reach the sim.
    /// </summary>
    [CreateAssetMenu(menuName = "TW/Sandbox/Projectile Config")]
    public class ProjectileConfigAsset : ScriptableObject
    {
        public ProjectileKind kind = ProjectileKind.Sword;

        [Header("Body")]
        [Tooltip("Collision radius. The sim knows every projectile as a sphere of this size at its TIP. " +
                 "Measure it with TW > Sandbox > Projectile Shape.")]
        [Min(0.01f)] public float radius = 0.25f;

        [Tooltip("Metres per second it is launched at.")]
        [Min(0f)] public float speed = 20f;

        [Tooltip("Inverse mass: bigger is lighter. 0 would be immovable.")]
        [Min(0.01f)] public float invMass = 2f;

        [Tooltip("Bounciness, 0 to 1. A blade that lodges never bounces, so this is moot when Sticky.")]
        [Range(0f, 1f)] public float restitution;

        [Tooltip("Damage dealt to whatever it lodges into, once, on the way in.")]
        [Min(0f)] public float damage;

        [Tooltip("Seconds it survives, in flight or lodged, before vanishing in place. Match this to the " +
                 "despawn animation: the sim removes it on the same tick for every peer, so the client can " +
                 "hang its despawn VFX on that.")]
        [Min(0.1f)] public float lifetimeSeconds = 4f;

        [Tooltip("Lodges into whatever it hits instead of bouncing off it.")]
        public bool sticky;

        [Header("Behaviour")]
        [Tooltip("Share of gravity it feels. Live spells fly straight (0); the sword was tuned with 1.")]
        [Min(0f)] public float gravityScale = 1f;
        [Tooltip("Kinematic trigger like the live boss spells: never pushes the ball, damages each player it " +
                 "touches once, passes through scenery unless Destroy On Scenery.")]
        public bool trigger;
        [Tooltip("Trigger only: vanish on the first player it damages.")]
        public bool destroyOnHit;
        [Tooltip("Trigger only: vanish on touching the level.")]
        public bool destroyOnScenery;
        [Tooltip("Launch at the nearest player's centre. Off = along the baked muzzle direction (a sweep).")]
        public bool aimAtTarget = true;
        [Tooltip("Radius gained per second of flight (the flame wave grows).")]
        [Min(0f)] public float radiusGrowthPerSecond;

        [Header("Blade (only used when Sticky)")]
        [Tooltip("How much projectile trails behind the TIP. This is BOTH the gameplay length and the " +
                 "distance the model is drawn pulled back, so the collision always matches the picture. " +
                 "For the sword, it is the pivot-to-tip distance the Projectile Shape tool measures.")]
        [Min(0f)] public float bladeLength;

        [Tooltip("How deep the tip drives past a scenery surface (ground, walls) when it lodges.")]
        [Min(0f)] public float embedDepth = 0.3f;

        [Tooltip("How deep the tip drives past a struck BODY's surface. Capped by that body's radius - " +
                 "at or above it the tip parks dead in the centre and going higher changes nothing.")]
        [Min(0f)] public float bodyEmbedDepth = 0.15f;

        [Tooltip("Speed and spin the victim keeps on a tick the lodged blade is dragging in the ground. " +
                 "1 = no drag. Lower bites harder; the ball's traction fights back, so the curve is steep.")]
        [Range(0.1f, 1f)] public float bladeGrip = 0.85f;

        [Tooltip("Points sampled along the blade when probing the floor. A long blade needs several, or " +
                 "its middle sweeps through the ground unnoticed.")]
        [Range(1, 16)] public int bladeDragSamples = 6;

        [Header("View")]
        [Tooltip("What renders this projectile. Any gameplay mover on it (a Projectile script, a collider " +
                 "stopper) is disabled on spawn - the sim owns the motion - so a live spell prefab can go " +
                 "straight in.")]
        public GameObject prefab;

        /// <summary>
        /// The runtime form: plain values, resolved once, so the per-tick code never dereferences an asset.
        /// Seconds become ticks here, because the sim counts only ticks.
        /// </summary>
        public ProjectileConfig ToRuntime() => new ProjectileConfig
        {
            Kind = kind,
            Radius = Fix64.FromFloat(radius),
            InvMass = Fix64.FromFloat(invMass),
            Restitution = Fix64.FromFloat(restitution),
            Speed = Fix64.FromFloat(speed),
            Damage = Fix64.FromFloat(damage),
            Sticky = sticky,
            LifetimeTicks = Mathf.Max(1, Mathf.RoundToInt(lifetimeSeconds * SimConfig.TicksPerSecond)),
            BladeLength = Fix64.FromFloat(bladeLength),
            EmbedDepth = Fix64.FromFloat(embedDepth),
            BodyEmbedDepth = Fix64.FromFloat(bodyEmbedDepth),
            BladeGrip = Fix64.FromFloat(bladeGrip),
            BladeDragSamples = Mathf.Max(1, bladeDragSamples),
            GravityScale = Fix64.FromFloat(gravityScale),
            IsTrigger = trigger,
            DestroyOnHit = destroyOnHit,
            DestroyOnScenery = destroyOnScenery,
            AimAtTarget = aimAtTarget,
            RadiusGrowthPerTick = Fix64.FromFloat(radiusGrowthPerSecond) * SimConfig.DeltaTime,
        };

        /// <summary>Builds the library the sim runs on. Kinds with no asset keep the built-in defaults.</summary>
        public static ProjectileLibrary BuildLibrary(IReadOnlyList<ProjectileConfigAsset> assets)
        {
            if (assets == null || assets.Count == 0) return ProjectileLibrary.Default;

            var configs = new List<ProjectileConfig>(assets.Count);
            foreach (ProjectileConfigAsset asset in assets)
                if (asset != null) configs.Add(asset.ToRuntime());

            return new ProjectileLibrary(configs.ToArray());
        }

        /// <summary>Fills this asset in with the values the sim ships with, as a starting point.</summary>
        public void ResetToSimDefaults()
        {
            ProjectileConfig defaults = ProjectileLibrary.DefaultFor(kind);

            radius = defaults.Radius.ToFloat();
            invMass = defaults.InvMass.ToFloat();
            restitution = defaults.Restitution.ToFloat();
            speed = defaults.Speed.ToFloat();
            damage = defaults.Damage.ToFloat();
            sticky = defaults.Sticky;
            lifetimeSeconds = defaults.LifetimeTicks / (float)SimConfig.TicksPerSecond;
            bladeLength = defaults.BladeLength.ToFloat();
            embedDepth = defaults.EmbedDepth.ToFloat();
            bodyEmbedDepth = defaults.BodyEmbedDepth.ToFloat();
            bladeGrip = defaults.BladeGrip.ToFloat();
            bladeDragSamples = defaults.BladeDragSamples;
            gravityScale = defaults.GravityScale.ToFloat();
            trigger = defaults.IsTrigger;
            destroyOnHit = defaults.DestroyOnHit;
            destroyOnScenery = defaults.DestroyOnScenery;
            aimAtTarget = defaults.AimAtTarget;
            radiusGrowthPerSecond = (defaults.RadiusGrowthPerTick * Fix64.FromInt(SimConfig.TicksPerSecond)).ToFloat();
        }
    }
}
