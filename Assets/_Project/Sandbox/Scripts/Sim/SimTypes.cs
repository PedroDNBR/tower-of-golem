using System;

namespace TW.Sandbox.Sim
{
    public enum BodyKind : byte
    {
        None = 0,
        Player = 1,
        Projectile = 2,
        Enemy = 3,
    }

    /// <summary>
    /// Which projectile an attack spawns. Maps the live game's spell prefabs (ObjectPoolController spell
    /// ids) onto the sim's baked-in projectile configs. Sword is the boss's thrown blade - it sticks into
    /// whatever it hits (Sticky), the same behaviour the live StopProjectileWhenCollide gives it.
    /// </summary>
    public enum ProjectileKind : byte
    {
        Fireball = 0,
        Rock = 1,
        Sword = 2,

        /// <summary>The boss's ThrowSpell fireball (live pool id FireBallProjectile): a trigger, not a body.</summary>
        EnemyFireball = 3,

        /// <summary>The boss's flame wave (live FireWaveProjectile): a short-lived trigger that grows as it goes.</summary>
        FireWave = 4,
    }

    /// <summary>Mirrors the live PlayerMovement.isRoundScenario split.</summary>
    public enum MovementFrame : byte
    {
        /// <summary>
        /// Fixed camera: W/S always drive world +Z/-Z and D/A always drive world +X/-X, wherever the
        /// ball happens to be. Matches PlayerMovement.NormalMovement.
        /// </summary>
        WorldAxis = 0,

        /// <summary>
        /// Tower floors: input is relative to the arena centre, so the camera can orbit and stay
        /// consistent. Matches PlayerMovement.AroundMovement.
        /// </summary>
        RadialAroundCenter = 1,
    }

    /// <summary>
    /// Every dynamic gameplay body is a sphere. A sphere is rotationally symmetric, so collision never
    /// depends on orientation - which is exactly why the solver needs no quaternions and no trig.
    /// </summary>
    public struct SimBody
    {
        public bool Active;
        public BodyKind Kind;

        /// <summary>For a Projectile body: WHICH projectile it is, so the view can render the right prefab
        /// (the boss's sword vs the player's fireball). Set at spawn from the attack's baked SpawnKind (or
        /// the player's own fire). Cosmetic - the physics it implies are already baked into Radius / InvMass
        /// / Sticky / speed - so it is carried on the wire but not part of the checksum.</summary>
        public ProjectileKind ProjectileKind;

        public FixVector3 Position;
        public FixVector3 Velocity;
        public FixVector3 AngularVelocity;

        public Fix64 Radius;

        /// <summary>Zero means immovable (enemies are driven by the server's AI, not by contacts).</summary>
        public Fix64 InvMass;

        public Fix64 Restitution;
        public Fix64 Friction;

        /// <summary>Client id that owns this body's input, or -1.</summary>
        public int Owner;

        /// <summary>Ticks left before despawn; only used by projectiles. -1 = never.</summary>
        public int Lifetime;

        /// <summary>True for the boss's thrown sword: lodges into whatever it hits instead of bouncing.</summary>
        public bool Sticky;

        /// <summary>Body index this is lodged into, or -1. Part of the state, so rollback undoes a bad stick.</summary>
        public int AttachedTo;

        /// <summary>Lodged into the STATIC world (a wall / the ground), frozen where it struck, instead of
        /// into a body. Mutually exclusive with AttachedTo. Counts down AttachTicksLeft like a body stick,
        /// then vanishes in place. Part of the state, so a mispredicted world-stick is undone by rollback.</summary>
        public bool StuckToWorld;

        /// <summary>Where on the host it lodged, in world offset at the moment of impact.</summary>
        public FixVector3 AttachOffset;

        /// <summary>
        /// Unit vector along a lodged blade, pointing from its buried TIP back out toward the hilt - the
        /// way it flew in, reversed. Distinct from AttachOffset, which is only WHERE the tip sits: a sword
        /// that hits a ball off-centre lodges along its flight, not along the ball's radius, and using the
        /// radial direction for the blade drew the gameplay line at an angle to the model. Rotates with the
        /// host so the whole blade turns rigidly with it.
        /// </summary>
        public FixVector3 BladeDirection;

        /// <summary>Ticks left stuck before it drops off.</summary>
        public int AttachTicksLeft;

        /// <summary>
        /// Yaw as a unit vector, never an angle: baked hitbox offsets are rotated by this, and angles
        /// would drag sin/cos into the sim and break determinism.
        /// </summary>
        public FixVector3 Facing;

        /// <summary>Attack currently running, or -1. With AttackStartTick this fully defines every hitbox.</summary>
        public int AttackId;

        public int AttackStartTick;

        /// <summary>Bit per body already hit by the current attack, so one swing cannot hit twice.</summary>
        public ulong AttackHitMask;

        // --- Enemy locomotion (kinematic; the server brain sets these, the sim executes them) ---

        /// <summary>Point the enemy is steering toward. Held between brain updates, so clients keep moving it.</summary>
        public FixVector3 MoveTarget;
        public bool HasMoveTarget;

        /// <summary>Metres per second this enemy walks toward its target.</summary>
        public Fix64 MoveSpeed;

        /// <summary>Point the enemy turns to face, e.g. the player it is about to attack.</summary>
        public FixVector3 FaceTarget;
        public bool HasFaceTarget;

        /// <summary>
        /// Position within the walk cycle, [0, 1). Advanced by DISTANCE walked, not by time, so the
        /// stride is deterministic and the feet do not slide. Drives both the walk hurtbox and the walk
        /// animation, so the body and the mesh agree.
        /// </summary>
        public Fix64 GaitPhase;

        // --- Enemy AI decision state ---
        // The server brain writes these, but they live on the BODY (not on the EnemyBrain object) so the
        // whole simulation state is self-contained: CopyTo/snapshot/rollback carry them for free, and any
        // peer can re-run the brain from world state alone. That last part is the point of Step 2 of the
        // netcode plan (input-only networking): a client resimulating a tick must land on the same AI
        // decisions the server made, which is only possible if the decision state travels with the world.

        /// <summary>What the brain last decided this enemy is doing. Persists across ticks - e.g. a fleeing
        /// citizen stays fleeing until it decides otherwise, so this cannot be recomputed from position alone.</summary>
        public EnemyState AiState;

        /// <summary>Ticks left in the gap AFTER a swing before this enemy may attack again.</summary>
        public int AttackCooldown;

        /// <summary>Whether the enemy was mid-attack last tick; edge-detects the END of a swing to start the
        /// cooldown, so a long attack cannot re-trigger the instant it finishes.</summary>
        public bool WasAttacking;

        /// <summary>Director flag: this enemy is past the crowd cap and must circle instead of piling on.
        /// Recomputed every tick before the brains think, so it is derived, not carried across ticks.</summary>
        public bool ForcedToCircle;

        /// <summary>Where a circling enemy is sent, relative to its target. Only meaningful while ForcedToCircle.</summary>
        public FixVector3 CircleOffset;

        /// <summary>Damage banked toward a stagger (the live EnemyHealth.damageUntilStagger). Crosses the
        /// poise threshold on a staggerable frame and the swing is cancelled; reset when that happens.</summary>
        public Fix64 PoiseDamage;

        /// <summary>Ticks of stagger stun left. While > 0 the enemy is interrupted and does nothing.</summary>
        public int StaggerTimer;

        /// <summary>The boss threw its weapon and has not got it back yet (the live Boss with every
        /// weaponsTransform disabled). Set and cleared by its attack tables' disarm / rearm frames; while it
        /// holds, the brain only plays the recover-weapon attack, like the live UnarmedState.</summary>
        public bool Unarmed;

        /// <summary>Body slot this enemy is after (the live currentPlayerInsight), or -1. Kept once acquired,
        /// as live keeps it however far the player goes; only the threat retarget or the target dying moves it.</summary>
        public int TargetIndex;

        /// <summary>Ticks until the next threat retarget (the live Boss re-picks its target every 3 s).</summary>
        public int RetargetTimer;

        // --- Threat this PLAYER has built against the enemies (the live BaseAI.threatTable entry). Stored on
        // the player, not per enemy pair: one boss per fight, and a per-pair table would not fit a body. ---
        public Fix64 ThreatTotal;
        public Fix64 ThreatRecent;
        public int LastThreatTick;

        /// <summary>Baked body shape, or -1 to use the single Radius sphere.</summary>
        public int HurtboxId;

        public Fix64 Health;
        public Fix64 MaxHealth;

        /// <summary>Dash stamina (the live PlayerMovement's dashTimerCount). Regens each tick, spent per
        /// dash, and gates dashing so it cannot be spammed. Part of the state, so rollback/snapshot carry it.</summary>
        public Fix64 DashStamina;

        /// <summary>
        /// Bodies that already damaged this one THIS tick. Contacts are solved several times per tick
        /// (substeps x solver iterations), so without this one ram would land four or more times.
        /// Mirrors the objectsThatDamaged list the live BaseHealth clears every LateUpdate.
        /// </summary>
        public ulong DamagedByMask;

        public bool IsAlive => MaxHealth == Fix64.Zero || Health > Fix64.Zero;

        /// <summary>Solid sphere: I = 2/5 m r^2, so 1/I = 5 / (2 m r^2) = 5 * invMass / (2 r^2).</summary>
        public Fix64 InvInertia
        {
            get
            {
                if (InvMass == Fix64.Zero || Radius == Fix64.Zero) return Fix64.Zero;
                return SimConfig.Five * InvMass / (SimConfig.Two * Radius * Radius);
            }
        }
    }

    /// <summary>One tick of intent from one player. This is the only thing a client ever sends.</summary>
    public struct SimInput : IEquatable<SimInput>
    {
        public int Tick;
        public Fix64 MoveX;
        public Fix64 MoveY;
        public bool Jump;
        public bool Dash;
        public bool Fire;

        /// <summary>
        /// Where the owner is aiming, as a world-XZ direction (X, Z). The owner derives it however it
        /// likes - a mouse raycast onto the ground on the local client, a stick, anything - because only
        /// the RESULTING direction crosses the wire and the sim only ever reads this. Zero means "no aim";
        /// firing then falls back to the steering direction, exactly as before aim existed. Not a unit
        /// vector on arrival (it is quantised at the boundary); the sim normalises it.
        /// </summary>
        public Fix64 AimX;
        public Fix64 AimY;

        public static SimInput Empty(int tick) => new SimInput { Tick = tick };

        public bool Equals(SimInput other) =>
            Tick == other.Tick && MoveX == other.MoveX && MoveY == other.MoveY &&
            Jump == other.Jump && Dash == other.Dash && Fire == other.Fire &&
            AimX == other.AimX && AimY == other.AimY;

        public override bool Equals(object obj) => obj is SimInput other && Equals(other);

        public override int GetHashCode() =>
            (Tick, MoveX.Raw, MoveY.Raw, Jump, Dash, Fire, AimX.Raw, AimY.Raw).GetHashCode();
    }

    /// <summary>
    /// One tick of command for one enemy, produced by the server-only brain and applied to the sim.
    /// Movement is held state (safe to reapply), but StartAttackId is an edge that must fire once - the
    /// same rule the player input uses for Jump/Dash/Fire. On a held/repeated intent, clear StartAttackId.
    /// </summary>
    public struct EnemyIntent
    {
        public bool HasMoveTarget;
        public FixVector3 MoveTarget;
        public Fix64 MoveSpeed;

        public bool HasFaceTarget;
        public FixVector3 FaceTarget;

        /// <summary>Attack to begin this tick, or -1. Never held: reapplying it would restart the swing.</summary>
        public int StartAttackId;

        public static EnemyIntent None => new EnemyIntent { StartAttackId = -1 };

        /// <summary>Keeps the movement command but drops the one-shot, for when an intent is repeated.</summary>
        public EnemyIntent AsHeld()
        {
            EnemyIntent held = this;
            held.StartAttackId = -1;
            return held;
        }
    }

    public static class SimConfig
    {
        public static readonly Fix64 Two = Fix64.FromInt(2);
        public static readonly Fix64 Five = Fix64.FromInt(5);

        /// <summary>The sim tick IS the network tick. One clock, or reconciliation can never line up.</summary>
        public const int TicksPerSecond = 60;
        public static readonly Fix64 DeltaTime = Fix64.One / Fix64.FromInt(TicksPerSecond);

        /// <summary>
        /// Baked into the assembly on purpose: every peer must agree on this, and a value that could
        /// differ per machine (an inspector field, say) would desync silently instead of failing loudly.
        /// Not a const, so the unselected branch still compiles and stays switchable.
        /// </summary>
        public static readonly MovementFrame Frame = MovementFrame.WorldAxis;

        // These mirror the live project so the slice feels like the game instead of a different one.
        // ProjectSettings/DynamicsManager: m_Gravity -9.81, m_DefaultMaxAngularSpeed 7.
        // PlayerGroup.prefab Rigidbody: m_Mass 1, m_Drag 0, m_AngularDrag 0.05.
        public static readonly Fix64 Gravity = Fix64.FromFloat(-9.81f);

        /// <summary>
        /// Fall below this and a body is considered to have left the world (through the floor, off an edge).
        /// It exists to stop a runaway coordinate: a body falling forever accelerates until its position
        /// overflows fixed point, which crashes the mesh test and - during rollback - resimulates a
        /// fast-mover at max substeps every snapshot, freezing the client. Well under any real terrain.
        /// </summary>
        public static readonly Fix64 KillFloorY = Fix64.FromInt(-40);

        /// <summary>Height a fallen player is dropped back in from, so it lands on the arena instead of the void.</summary>
        public static readonly Fix64 FallRecoveryHeight = Fix64.FromInt(12);

        /// <summary>Angular acceleration applied by input; the ball is torque driven, like the current game.</summary>
        public static readonly Fix64 TorqueAccel = Fix64.FromFloat(90f);

        /// <summary>
        /// Rolling speed is exactly this times the radius, because a rolling sphere satisfies v = w * r.
        /// Raising this is the single biggest lever on how fast the ball ends up going.
        /// The live Rigidbody's cap is 7, but a PhysX ball does not roll cleanly: it hops and slips at the
        /// contact, and the parity probe measured it moving at ~2.2-2.4 m/s on a flat floor while spinning at
        /// 7 rad/s (r 0.392 would give 2.74). The sim ball rolls without slipping, so 5.9 (2.31 m/s) is the
        /// cap that gives the original's actual ground speed.
        /// </summary>
        public static readonly Fix64 MaxAngularSpeed = Fix64.FromFloat(5.9f);

        /// <summary>
        /// Rolling resistance - and THE lever on how fast the ball coasts to a stop. Once the ball rolls
        /// without slipping, contact friction is correctly zero, so PlayerFriction does nothing to a
        /// free-rolling ball; this is the only thing that bleeds its speed. Think of it as the roughness of
        /// a real, imperfect sphere: 0.05 mirrors the live Rigidbody's angular drag (barely slows, ~5%/s),
        /// higher stops it faster (0.3 ~= 26%/s, 0.6 ~= 45%/s). Tune here, not on the friction.
        /// 0.6 matches the original's coast on a flat floor (parity probe: ~2.9 s worth of starting speed
        /// travelled in the first 4 s after letting go, live and sim alike).
        /// </summary>
        public static readonly Fix64 AngularDamping = Fix64.FromFloat(0.6f);

        /// <summary>
        /// Linear drag, on top of rolling resistance. The live Rigidbody used 0, and a rolling ball does not
        /// need it, but a small value gives a firmer floor to the deceleration at low speed if wanted.
        /// </summary>
        public static readonly Fix64 LinearDamping = Fix64.Zero;

        // Live PlayerGroup.prefab values (PlayerMovement.jump / dash NetworkVariables), not the code defaults
        // of 5: the prefab overrides them. Both are impulses on a 1 kg ball, so they are speeds here.
        public static readonly Fix64 JumpSpeed = Fix64.FromFloat(5.5f);
        public static readonly Fix64 DashSpeed = Fix64.FromFloat(6.6f);

        // Dash is STAMINA-gated, mirroring the live PlayerMovement so it cannot be spammed (dash 5,
        // dashTime/max 1.3, dashCost 0.5, dashRegen 0.5/s). Stamina regens every tick and each dash spends
        // a chunk; with these numbers that is a burst of ~2 dashes then ~1 dash/second sustained. Without
        // this the ball flies around far faster than real play - and, on the netcode side, a spammed dash
        // is an erratic input the remote peer must reconcile almost every tick.
        public static readonly Fix64 DashMaxStamina = Fix64.FromFloat(1.3f);
        public static readonly Fix64 DashCost = Fix64.FromFloat(0.5f);
        public static readonly Fix64 DashRegenPerSecond = Fix64.FromFloat(0.5f);

        public static readonly Fix64 ArenaRadius = Fix64.FromFloat(30f);
        public static readonly Fix64 GroundY = Fix64.Zero;

        /// <summary>
        /// Side of one broad-phase cell in the collision mesh's XZ grid. A body only tests triangles in the
        /// cells its own little box overlaps, so this trades memory (smaller = more cells) for candidates
        /// per query (larger = more triangles to reject). Around a couple of body-widths is the sweet spot.
        /// </summary>
        public static readonly Fix64 MeshCellSize = Fix64.FromFloat(2f);

        /// <summary>
        /// How far past its own radius a body still counts as touching the ground, for the jump check. A
        /// resting ball sits a hair above the surface (penetration is only corrected to the slop), and on a
        /// slope its lowest point is above the surface directly below it - so a little skin is needed, and
        /// it doubles as a touch of coyote time.
        /// </summary>
        public static readonly Fix64 GroundProbeSkin = Fix64.FromFloat(0.08f);

        /// <summary>
        /// Smallest upward tilt of a surface normal that still counts as ground you can jump off. 0.5 is
        /// about a 60 degree slope; a wall (normal near horizontal) is below it, so you cannot jump while
        /// scraping down one.
        /// </summary>
        public static readonly Fix64 GroundNormalMinY = Fix64.FromFloat(0.5f);

        // The live ball's SphereCollider in world metres, as LiveParityProbe measured it in TestBossArena.
        public static readonly Fix64 PlayerRadius = Fix64.FromFloat(0.392f);
        public static readonly Fix64 PlayerRestitution = Fix64.FromFloat(0.25f);
        public static readonly Fix64 PlayerFriction = Fix64.FromFloat(0.6f);
        public static readonly Fix64 PlayerInvMass = Fix64.One;

        // Bounce strength is data, not code: heavy + bouncy rock shoves you, light fire barely does.
        // Tune against the player's own top speed (MaxAngularSpeed * PlayerRadius = 3.5 m/s), since a
        // shove only reads as a shove relative to how fast the player can move under their own power.
        // Impulse on a resting player is (1 + e) * speed / (playerInvMass + projectileInvMass).

        // Speeds taken from the live prefabs that use Projectile.cs: fireball speed 30, thrown sword 75.
        // At 60 Hz that is 0.5 m and 1.25 m of travel per tick against radii well under that, so a
        // single discrete step per tick WOULD tunnel straight through the player. Integration is
        // substepped to keep every step shorter than the smallest radius; see SimConfig.SubstepsFor.

        /// <summary>Heavy and bouncy: shoves the player around.</summary>
        public static readonly Fix64 RockRadius = Fix64.FromFloat(0.45f);
        public static readonly Fix64 RockInvMass = Fix64.FromFloat(3f);
        public static readonly Fix64 RockRestitution = Fix64.FromFloat(0.8f);
        public static readonly Fix64 RockSpeed = Fix64.FromFloat(18f);

        /// <summary>Fireball: live prefab speed 30. Light and dead, so it nudges rather than launches.</summary>
        public static readonly Fix64 FireRadius = Fix64.FromFloat(0.35f);
        public static readonly Fix64 FireInvMass = Fix64.FromFloat(12f);
        public static readonly Fix64 FireRestitution = Fix64.FromFloat(0.1f);
        public static readonly Fix64 FireSpeed = Fix64.FromFloat(30f);

        // Boss spells, from the live prefabs (FireBallSpell, FireWaveProjectile). Both are kinematic triggers
        // in the original: they never push the ball, they only deal damage on touch.
        // Fireball: 0.5 m, 30 m/s, 6 s, destroyed on hit or on scenery. Its damage is 1 on contact plus 1 from
        // the explosion it spawns when destroyed; the parity probe saw exactly two -1 ticks per ThrowSpell,
        // so the sim deals the 2 on contact.
        public static readonly Fix64 EnemyFireballRadius = Fix64.FromFloat(0.5f);
        public static readonly Fix64 EnemyFireballSpeed = Fix64.FromFloat(30f);
        public static readonly Fix64 EnemyFireballDamage = Fix64.FromFloat(2f);
        public const int EnemyFireballLifetimeTicks = TicksPerSecond * 6;

        // Flame wave: GrowSizeOvertime scales a 0.5 m sphere from 0.2 by +4.5 per second, so its radius
        // goes 0.1 m -> 1.45 m over its 0.6 s life (DestroyOnTime); 6.2 m/s; 0.3 damage per wave touched.
        public static readonly Fix64 FireWaveRadius = Fix64.FromFloat(0.1f);
        public static readonly Fix64 FireWaveRadiusGrowthPerSecond = Fix64.FromFloat(2.25f);
        public static readonly Fix64 FireWaveSpeed = Fix64.FromFloat(6.2f);
        public static readonly Fix64 FireWaveDamage = Fix64.FromFloat(0.3f);
        public const int FireWaveLifetimeTicks = 36;

        /// <summary>Thrown sword: live prefab speed 75. Sticks into whoever it hits.</summary>
        /// <summary>Measured: the blade's cross-section is 0.38 thick by 1.00 wide, so a sphere for it sits
        /// between half the thickness (0.19) and half the width (0.50). Split the difference.</summary>
        public static readonly Fix64 SwordRadius = Fix64.FromFloat(0.35f);
        public static readonly Fix64 SwordInvMass = Fix64.FromFloat(2f);

        // ---- Sword burial: the two knobs for how deep a lodged blade sinks ----
        // Both are "how far past the struck SURFACE the tip ends up", measured from the contact skin, so a
        // graze and a 75 m/s slam bury the same. Without them the blade would stop dead on the boundary,
        // which reads as resting against the surface rather than driven into it. Turn up to sink deeper,
        // down to leave more standing proud. The blade gizmo draws the grey surface marker at exactly this
        // distance from the yellow tip, so you can dial them in by eye.
        //
        // They live here, not on a component in the scene, because they are SIMULATION values: the depth
        // decides where the blade collides, so every peer has to compute the same one or the sword drags
        // differently on each machine. Scene-serialized fields could silently differ between builds.

        /// <summary>Tip depth past a SCENERY surface (ground, walls).</summary>
        public static readonly Fix64 SwordEmbedDepth = Fix64.FromFloat(0.5f);

        /// <summary>
        /// Tip depth past a struck BODY's surface. Kept separate from the scenery depth so a blade can bite
        /// deeper into dirt than into someone.
        ///
        /// CAPPED AT PlayerRadius (0.5): the tip is placed at `Radius - this` from the ball's centre and
        /// clamped at zero, so anything from 0.5 upward parks it dead in the middle and looks identical -
        /// which is why raising it to 3 changed nothing. Read it as a fraction of the 0.5 ball:
        /// 0.1 = a fifth in, 0.15 = a third in, 0.25 = halfway, 0.5+ = buried to the centre.
        /// </summary>
        public static readonly Fix64 SwordBodyEmbedDepth = Fix64.FromFloat(0.15f);

        /// <summary>
        /// Length of the blade behind its tip - the gameplay twin of the view's per-prefab tipOffset, so
        /// keep the two equal or the sword will catch on things where the picture does not show it. The sim
        /// tracks only the tip; this is how much sword trails it. Both lodged cases derive from it: stuck in
        /// a player the blade reaches this far past the buried tip (the spike on the wheel), and stuck in
        /// scenery whatever is left after SwordEmbedDepth stands proud of the surface as an obstacle.
        /// </summary>
        public static readonly Fix64 SwordBladeLength = Fix64.FromFloat(3.58f);

        /// <summary>How many points along a lodged blade are probed against the floor for the drag. The
        /// blade is metres long against a half-metre ball, so testing only its far end would let the whole
        /// middle sweep through the ground unnoticed. More samples is finer and dearer.</summary>
        public const int BladeDragSamples = 6;


        /// <summary>
        /// Fraction of the player's speed and spin kept on a tick where the lodged blade is in the ground.
        /// Below 1 it scrubs the roll, so a stuck sword really does slow you down; lower bites harder. The
        /// ball's traction fights back every tick, so the curve is steeper than it looks - measured over
        /// two seconds of driving against a 6.37 m clean run: 0.92 -> 5.26 m, 0.88 -> 4.17, 0.85 -> ~3.5
        /// (about half speed, chosen), 0.82 -> 2.94, 0.70 -> 2.23.
        /// </summary>
        public static readonly Fix64 LodgedBladeGrip = Fix64.FromFloat(0.85f);
        public static readonly Fix64 SwordRestitution = Fix64.Zero;
        public static readonly Fix64 SwordSpeed = Fix64.FromFloat(75f);

        /// <summary>
        /// How long a lodged sword lasts before it VANISHES IN PLACE (the client plays its despawn VFX
        /// then). THIS is the sword's despawn clock, not ProjectileLifetimeTicks - that one only governs a
        /// sword that never hit anything. Its own value so you can line it up with the sword's animation:
        /// ticks at TicksPerSecond, so a whole second is 60 and half a second is 30. 2.5 s here.
        /// </summary>
        public const int SwordLifetimeTicks = TicksPerSecond * 5 / 2;

        /// <summary>Smallest radius in play; the substep budget is sized against it.</summary>
        public static readonly Fix64 SmallestRadius = Fix64.FromFloat(0.25f);

        /// <summary>
        /// Number of integration substeps needed so nothing moves more than half its own radius in one
        /// step. Derived from the state, so it is identical on every peer and cannot desync.
        /// </summary>
        public const int MaxSubsteps = 8;

        public static readonly Fix64 ProjectileFriction = Fix64.FromFloat(0.2f);
        public const int ProjectileLifetimeTicks = TicksPerSecond * 4;
        public const int FireCooldownTicks = 12;

        /// <summary>
        /// How far above the player's centre a shot leaves - the "muzzle", mirroring the live
        /// PlayerSpell.SpellcasterHeightOffset (1.6 above the player). 1.1 above the 0.5 centre lands the
        /// muzzle ~1.6 above the ground. Must clear PlayerRadius + the projectile radius (~0.95 for a rock)
        /// or the shot spawns inside the shooter; gravity then arcs the horizontal shot down into the
        /// enemy's height over a good range.
        /// </summary>
        public static readonly Fix64 MuzzleHeight = Fix64.FromFloat(1.1f);

        // Threat, from the live BaseAI constants: score = total * 1.5 + recent * 2 (if hit within 5 s)
        // + max(0, 15 - distance) + jitter in [0, 2), re-picked every 3 s; recent damage fades 0.2 a second.
        public static readonly Fix64 ThreatDecayPerSecond = Fix64.FromFloat(0.2f);
        public static readonly Fix64 ThreatTotalWeight = Fix64.FromFloat(1.5f);
        public static readonly Fix64 ThreatRecentWeight = Fix64.FromInt(2);
        public const int ThreatRecentWindowTicks = TicksPerSecond * 5;
        public static readonly Fix64 ThreatProximityRange = Fix64.FromInt(15);
        public static readonly Fix64 ThreatJitter = Fix64.FromInt(2);
        public const int RetargetIntervalTicks = TicksPerSecond * 3;

        /// <summary>Seeds the enemy stream when the brain draws first (weighted pick, threat jitter).</summary>
        public const uint EnemyBrainSeed = 0x5EED1E55u;

        public static readonly Fix64 EnemyRadius = Fix64.FromFloat(0.8f);
        public static readonly Fix64 EnemyRestitution = Fix64.FromFloat(0.4f);

        /// <summary>
        /// How hard a landed attack hitbox shoves the player, along the attacker's facing. 0 = the original:
        /// the live DealDamageWhenTriggerEnter only deals damage, it applies no force, and the parity probe saw
        /// the ball sit still through the HeavyStep hits. The ball still gets pushed by the boss's BODY.
        /// </summary>
        public static readonly Fix64 AttackKnockback = Fix64.Zero;

        /// <summary>
        /// How fast a boss turns toward its target: the fraction of the remaining angle turned per tick
        /// (FixBasis.TurnToward is a true slerp). The live BaseAI slerps by Time.deltaTime * rotationSpeed
        /// (10) every Update, an exponential approach at ~10/s: 1 - e^(-10/60) = 0.1535 per 60 Hz tick.
        /// (Being per-frame, live turns a touch faster at low frame rates: 1/6 per frame at 60 fps.)
        /// </summary>
        public static readonly Fix64 TurnRate = Fix64.FromFloat(0.1535f);

        /// <summary>Enemy considers itself "at" its move target within this distance, to stop jittering on it.</summary>
        public static readonly Fix64 EnemyArriveDistance = Fix64.FromFloat(0.1f);

        /// <summary>How close to its PreferredRange an enemy must be to just hold and face instead of
        /// repositioning. A band, so it settles at its style distance rather than creeping in and out.</summary>
        public static readonly Fix64 EnemyRepositionTolerance = Fix64.FromFloat(0.5f);

        /// <summary>Metres of walking per full gait cycle. Tune so the feet do not slide or skate.</summary>
        public static readonly Fix64 StrideLength = Fix64.FromFloat(2.0f);

        /// <summary>Fraction of a cycle the gait eases back toward rest per second when the enemy stops.</summary>
        public static readonly Fix64 GaitReturnRate = Fix64.FromFloat(2.0f);

        // --- Ramming damage: the player is a rock, so throwing yourself at things IS the attack ---

        /// <summary>
        /// Closing speed below which a ram does nothing. Tuned against the player's own top speed
        /// (MaxAngularSpeed * PlayerRadius = 3.5 m/s) so a plain roll barely counts and a dash hurts.
        /// The live game used 8 m/s against a much faster PhysX ball.
        /// </summary>
        public static readonly Fix64 RamMinSpeed = Fix64.FromFloat(3f);

        /// <summary>Damage per m/s of closing speed above the threshold. Live game used 1.5.</summary>
        public static readonly Fix64 RamDamagePerSpeed = Fix64.FromFloat(1.5f);

        /// <summary>Damage a landed attack hitbox does to a player.</summary>
        public static readonly Fix64 AttackDamage = Fix64.FromFloat(10f);

        /// <summary>Damage a thrown sword deals when it lodges into a player. Matches the live
        /// FireSwordProjectile prefab (DealDamageWhenTrigger damage = 2); dealt once, when it sticks.</summary>
        public static readonly Fix64 SwordDamage = Fix64.FromInt(2);

        public static readonly Fix64 PlayerMaxHealth = Fix64.FromInt(100);
        public static readonly Fix64 EnemyMaxHealth = Fix64.FromInt(60);

        /// <summary>
        /// Damage an enemy banks before a stagger (the live EnemyHealth.maxDamageUntilStagger). It only
        /// staggers on a frame its attack allows (see AttackTable.CanStagger) or when not attacking, so an
        /// armored swing lets the poise build until the window opens.
        /// </summary>
        public static readonly Fix64 EnemyMaxPoise = Fix64.FromInt(20);

        /// <summary>How long a staggered enemy is stunned (swing cancelled, no action) before it recovers.</summary>
        public const int StaggerDurationTicks = TicksPerSecond * 3 / 4;

        /// <summary>Fraction of overlap resolved per tick. 1 would jitter, 0 would sink.</summary>
        public static readonly Fix64 PenetrationCorrection = Fix64.FromFloat(0.8f);
        public static readonly Fix64 PenetrationSlop = Fix64.FromFloat(0.005f);

        /// <summary>Below this closing speed, bounce is suppressed so the ball settles instead of buzzing.</summary>
        public static readonly Fix64 RestitutionThreshold = Fix64.FromFloat(1.0f);

        /// <summary>
        /// Arcade traction. Fraction of the contact-point slip removed per tick while grounded, ON TOP of
        /// gravity-limited friction. Physical friction can only grip as hard as m*g allows, so the huge
        /// TorqueAccel spins the ball faster than the ground catches and it "peels out" on hard braking or
        /// reversal. This closes that gap. 0 = pure physics (slidey, peels out); 1 = perfectly locked
        /// rolling (tightest, no slip ever). It only touches tangential slip while grounded, so momentum
        /// and bounces are untouched - only the wheelspin goes. Tune to taste.
        /// 0.15 is the parity value: the original is plain PhysX friction (no extra grip), so a dash there
        /// keeps nearly all of its 6.6 m/s on the first frame and slides ~3.3 m in a second; 0.5 ate a
        /// third of that on contact. Expect a little more peel-out on hard reversals, like the original.
        /// </summary>
        public static readonly Fix64 RollGrip = Fix64.FromFloat(0.15f);

        public const int MaxBodies = 64;
        public const int SolverIterations = 4;
    }
}
