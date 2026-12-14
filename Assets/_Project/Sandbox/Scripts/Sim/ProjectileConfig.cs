namespace TW.Sandbox.Sim
{
    /// <summary>
    /// Everything the simulation needs to know about one kind of projectile, in one place.
    ///
    /// These used to be constants scattered through SimConfig, with the matching VISUAL numbers living
    /// separately on the view - so the sword's gameplay length and its drawn length were two values nobody
    /// could keep in step, and they drifted into collisions that happened where the picture did not show
    /// them. Authoring them together as an asset fixes that at the source, and costs nothing: a config is
    /// resolved ONCE at load into this plain struct, so the per-tick code touches no ScriptableObject.
    ///
    /// Serialized config is as deterministic as a compiled constant - every peer runs a build carrying the
    /// same assets, which is already how the attack tables, the hurtboxes and the whole level's collision
    /// mesh reach the sim.
    /// </summary>
    public struct ProjectileConfig
    {
        public ProjectileKind Kind;

        // ---- Body ----
        public Fix64 Radius;
        public Fix64 InvMass;
        public Fix64 Restitution;
        public Fix64 Speed;
        public Fix64 Damage;

        /// <summary>Lodges into whatever it hits instead of bouncing off it.</summary>
        public bool Sticky;

        /// <summary>Ticks it survives, whether in flight or lodged, before vanishing in place.</summary>
        public int LifetimeTicks;

        // ---- Blade (only meaningful while Sticky) ----

        /// <summary>
        /// How much projectile trails behind the TIP, which is the point the sim actually tracks. Must match
        /// the view's tip offset for the same kind - they live in the same asset precisely so they cannot
        /// disagree.
        /// </summary>
        public Fix64 BladeLength;

        /// <summary>How deep the tip drives past a scenery surface when it lodges.</summary>
        public Fix64 EmbedDepth;

        /// <summary>How deep the tip drives past a struck BODY's surface. Capped by that body's radius.</summary>
        public Fix64 BodyEmbedDepth;

        /// <summary>Speed and spin a lodged blade leaves its host on a tick it is dragging in the ground.</summary>
        public Fix64 BladeGrip;

        /// <summary>Points sampled along a lodged blade when probing the floor for that drag.</summary>
        public int BladeDragSamples;
    }

    /// <summary>
    /// Projectile configs by kind. Built once from the assets on the runner; falls back to the SimConfig
    /// values for any kind left unassigned, so an unconfigured scene behaves exactly as before.
    /// </summary>
    public sealed class ProjectileLibrary
    {
        private const int KindCount = 3;

        private readonly ProjectileConfig[] byKind = new ProjectileConfig[KindCount];

        public ProjectileLibrary(params ProjectileConfig[] configs)
        {
            for (int i = 0; i < KindCount; i++) byKind[i] = DefaultFor((ProjectileKind)i);

            if (configs == null) return;
            foreach (ProjectileConfig config in configs)
            {
                int index = (int)config.Kind;
                if (index >= 0 && index < KindCount) byKind[index] = config;
            }
        }

        public ProjectileConfig Get(ProjectileKind kind)
        {
            int index = (int)kind;
            return index >= 0 && index < KindCount ? byKind[index] : byKind[0];
        }

        public static readonly ProjectileLibrary Default = new ProjectileLibrary();

        /// <summary>The values the sim shipped with, so nothing changes until an asset says otherwise.</summary>
        public static ProjectileConfig DefaultFor(ProjectileKind kind)
        {
            var config = new ProjectileConfig
            {
                Kind = kind,
                LifetimeTicks = SimConfig.ProjectileLifetimeTicks,
                BladeLength = SimConfig.SwordBladeLength,
                EmbedDepth = SimConfig.SwordEmbedDepth,
                BodyEmbedDepth = SimConfig.SwordBodyEmbedDepth,
                BladeGrip = SimConfig.LodgedBladeGrip,
                BladeDragSamples = SimConfig.BladeDragSamples,
            };

            switch (kind)
            {
                case ProjectileKind.Rock:
                    config.Radius = SimConfig.RockRadius;
                    config.InvMass = SimConfig.RockInvMass;
                    config.Restitution = SimConfig.RockRestitution;
                    config.Speed = SimConfig.RockSpeed;
                    break;

                case ProjectileKind.Sword:
                    config.Radius = SimConfig.SwordRadius;
                    config.InvMass = SimConfig.SwordInvMass;
                    config.Restitution = SimConfig.SwordRestitution;
                    config.Speed = SimConfig.SwordSpeed;
                    config.Damage = SimConfig.SwordDamage;
                    config.Sticky = true;
                    config.LifetimeTicks = SimConfig.SwordLifetimeTicks;
                    break;

                default:
                    config.Radius = SimConfig.FireRadius;
                    config.InvMass = SimConfig.FireInvMass;
                    config.Restitution = SimConfig.FireRestitution;
                    config.Speed = SimConfig.FireSpeed;
                    break;
            }

            return config;
        }
    }
}
