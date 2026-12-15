using System;

namespace TW.Sandbox.Sim
{
    /// <summary>
    /// The authoritative game state and the only thing allowed to change it.
    /// Pure C#: no UnityEngine, no float, no Time.deltaTime, no randomness that isn't seeded.
    /// Step() is a pure function of (state, inputs), so the server and every client that replays the
    /// same inputs land on bit-identical state. That is what makes prediction correctable instead of guessy.
    /// </summary>
    public sealed class SimWorld
    {
        public int Tick;

        public readonly SimBody[] Bodies = new SimBody[SimConfig.MaxBodies];

        private readonly int[] fireCooldown = new int[SimConfig.MaxBodies];

        /// <summary>Seeded so that any spawn jitter stays reproducible across machines.</summary>
        private uint randomState;

        /// <summary>
        /// Second, independent PRNG stream, for the enemy director's wander. Kept separate from
        /// <see cref="randomState"/> so enemy roaming and projectile jitter never draw from the same
        /// sequence and correlate. It is part of the simulation state (CopyTo/snapshot/checksum), so a
        /// rollback restores it and a client re-running the brain draws the same wander points the server
        /// did. Zero means "not seeded yet": the wander seeds it on first use (see <see cref="SeededWander"/>),
        /// and - unlike randomState - zero must be preserved on import so a snapshot taken before any enemy
        /// roamed restores as still-unseeded rather than being coerced to a live value.
        /// </summary>
        private uint enemyRandomState;

        /// <summary>Baked attack frame data. Must be identical on every peer or hitboxes desync.</summary>
        public readonly AttackLibrary Attacks;

        /// <summary>Baked body shapes. Must be identical on every peer, same as the attacks.</summary>
        public readonly HurtboxLibrary Hurtboxes;

        /// <summary>
        /// The level's collision geometry, or null for the old flat-plane arena. Baked from the scenario
        /// mesh, so it is the same on every peer. When present it replaces the flat ground and the round
        /// arena wall: the mesh is the floor, the ramps and the walls.
        /// </summary>
        public readonly CollisionMesh Mesh;

        /// <summary>Reused per body per tick so mesh queries never allocate inside Step.</summary>
        private readonly int[] meshCandidates = new int[256];

        /// <summary>Per-kind projectile config, resolved once at load - never read through an asset here.</summary>
        public readonly ProjectileLibrary Projectiles;

        public SimWorld(uint seed = 1, AttackLibrary attacks = null, HurtboxLibrary hurtboxes = null,
            CollisionMesh mesh = null, ProjectileLibrary projectiles = null)
        {
            randomState = seed == 0 ? 1u : seed;
            Attacks = attacks ?? AttackLibrary.Empty;
            Hurtboxes = hurtboxes ?? HurtboxLibrary.Empty;
            Mesh = mesh;
            Projectiles = projectiles ?? ProjectileLibrary.Default;
        }

        public int AddBody(in SimBody body)
        {
            for (int i = 0; i < Bodies.Length; i++)
            {
                if (Bodies[i].Active) continue;

                Bodies[i] = body;
                Bodies[i].Active = true;

                // default(int) is 0, which would read as "stuck to body 0" and "running attack 0".
                // default(FixVector3) is zero, which is not a legal facing. Every spawn must fix these.
                if (Bodies[i].AttachTicksLeft == 0) Bodies[i].AttachedTo = -1;
                if (Bodies[i].AttackStartTick == 0 && Bodies[i].AttackHitMask == 0) Bodies[i].AttackId = -1;
                if (Bodies[i].Kind != BodyKind.Enemy) Bodies[i].HurtboxId = -1;
                if (Bodies[i].Facing.SqrMagnitude == Fix64.Zero)
                    Bodies[i].Facing = new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.One);

                fireCooldown[i] = 0;
                return i;
            }
            return -1;
        }

        public int SpawnPlayer(int owner, FixVector3 position) => AddBody(NewPlayerBody(owner, position));

        private static SimBody NewPlayerBody(int owner, FixVector3 position) => new SimBody
        {
            Kind = BodyKind.Player,
            Position = position,
            Radius = SimConfig.PlayerRadius,
            InvMass = SimConfig.PlayerInvMass,
            Restitution = SimConfig.PlayerRestitution,
            Friction = SimConfig.PlayerFriction,
            Owner = owner,
            Lifetime = -1,
            Health = SimConfig.PlayerMaxHealth,
            MaxHealth = SimConfig.PlayerMaxHealth,
            // Start full so a fresh player can dash right away (the live game starts empty and ramps up;
            // the point here is the anti-spam limit, not the ramp).
            DashStamina = SimConfig.DashMaxStamina,
        };

        /// <summary>
        /// Drops a player slot out of the simulation entirely. An unowned slot must still EXIST so the body
        /// layout is the same on every peer, but as an inactive body it is skipped by everything - the
        /// solver, the enemy's target search, rendering, the snapshot - so a boss can never lock onto a
        /// player who is not there. Reversed by <see cref="RespawnPlayer"/> when the slot is claimed.
        /// </summary>
        public void DeactivatePlayer(int index)
        {
            if (index < 0 || index >= Bodies.Length || Bodies[index].Kind != BodyKind.Player) return;
            Bodies[index].Active = false;
        }

        /// <summary>Brings a slot back as a fresh player at <paramref name="position"/> (claim / late join).</summary>
        public void RespawnPlayer(int index, FixVector3 position)
        {
            if (index < 0 || index >= Bodies.Length) return;

            Bodies[index] = NewPlayerBody(index, position);
            Bodies[index].Active = true;
            Bodies[index].AttackId = -1;
            Bodies[index].AttachedTo = -1;
            Bodies[index].HurtboxId = -1;
            Bodies[index].Facing = new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.One);
            Bodies[index].DashStamina = SimConfig.DashMaxStamina;
            fireCooldown[index] = 0;
        }

        public int SpawnEnemy(FixVector3 position, int hurtboxId = -1)
        {
            return AddBody(new SimBody
            {
                Kind = BodyKind.Enemy,
                HurtboxId = hurtboxId,
                Position = position,
                Radius = SimConfig.EnemyRadius,
                InvMass = Fix64.Zero, // server AI drives it; contacts must not push it around
                Restitution = SimConfig.EnemyRestitution,
                Friction = SimConfig.PlayerFriction,
                Owner = -1,
                Lifetime = -1,
                AttackId = -1,
                AttachedTo = -1,
                TargetIndex = -1,
                Health = SimConfig.EnemyMaxHealth,
                MaxHealth = SimConfig.EnemyMaxHealth,
            });
        }

        /// <summary>Turns a body toward a point using nlerp; no trig, so it stays bit-exact.</summary>
        public void FaceToward(int bodyIndex, FixVector3 target, Fix64 rate)
        {
            ref SimBody body = ref Bodies[bodyIndex];
            if (!body.Active) return;

            var basis = new FixBasis(body.Facing);
            body.Facing = basis.TurnToward(target - body.Position, rate).Forward;
        }

        /// <summary>
        /// Applies one enemy command. Movement is stored on the body and executed every tick; the
        /// attack trigger fires once. Called by the server brain (and by clients replaying the
        /// replicated intent stream) - never invented locally, or peers steer enemies differently.
        /// </summary>
        public void ApplyEnemyIntent(int bodyIndex, in EnemyIntent intent)
        {
            ref SimBody body = ref Bodies[bodyIndex];
            if (!body.Active || body.Kind != BodyKind.Enemy) return;

            body.HasMoveTarget = intent.HasMoveTarget;
            if (intent.HasMoveTarget)
            {
                body.MoveTarget = intent.MoveTarget;
                body.MoveSpeed = intent.MoveSpeed;
            }

            body.HasFaceTarget = intent.HasFaceTarget;
            if (intent.HasFaceTarget) body.FaceTarget = intent.FaceTarget;

            if (intent.StartAttackId >= 0) StartAttack(bodyIndex, intent.StartAttackId);
        }

        /// <summary>Advances exactly one tick. Never call this with a variable timestep.</summary>
        public void Step(SimInput[] inputsByOwner)
        {
            TickStagger();
            ApplyInputs(inputsByOwner);
            ExecuteEnemyLocomotion();
            GroundKinematicBodies();

            // A thrown sword covers 1.25 m per tick against a 0.25 m radius: integrated in one step it
            // would teleport clean through a player. Substepping keeps every step shorter than the
            // smallest body, so discrete contact tests stay valid without a swept test.
            int substeps = RequiredSubsteps();
            Fix64 stepDelta = SimConfig.DeltaTime / Fix64.FromInt(substeps);

            for (int step = 0; step < substeps; step++)
            {
                Integrate(stepDelta);

                for (int i = 0; i < SimConfig.SolverIterations; i++)
                    ResolveContacts();

                ResolveStaticContacts();
            }

            ApplyTraction();
            ClampPlayerSpin();
            GrowProjectiles();
            DecayThreat();

            EvaluateAttacks();
            FollowAttachments();
            CatchFallenBodies();
            ExpireBodies();
            ClearDamageMasks();

            Tick++;
        }

        /// <summary>
        /// Counts down each stunned enemy's stagger, at the very start of the tick so a stagger dealt DURING
        /// this tick's contacts is not shortened by it. When it hits zero the brain picks the enemy up again.
        /// </summary>
        private void TickStagger()
        {
            for (int i = 0; i < Bodies.Length; i++)
                if (Bodies[i].Active && Bodies[i].StaggerTimer > 0) Bodies[i].StaggerTimer--;
        }

        /// <summary>One ram lands once per tick, no matter how many solver iterations saw the contact.</summary>
        private void ClearDamageMasks()
        {
            for (int i = 0; i < Bodies.Length; i++)
            {
                if (Bodies[i].DamagedByMask != 0) Bodies[i].DamagedByMask = 0;
            }
        }

        /// <summary>Begins a baked attack. Id plus start tick is the whole of it; every peer derives the rest.</summary>
        public void StartAttack(int bodyIndex, int attackId)
        {
            ref SimBody body = ref Bodies[bodyIndex];
            if (!body.Active || Attacks.Get(attackId) == null) return;

            body.AttackId = attackId;
            body.AttackStartTick = Tick;
            body.AttackHitMask = 0;
        }

        /// <summary>
        /// Reads the baked table instead of the Animator. Position of every hitbox on every tick is a
        /// pure function of (attackId, tick - startTick, attacker position, attacker facing), so the
        /// client predicts boss attacks exactly rather than waiting to be told it was hit.
        /// </summary>
        private void EvaluateAttacks()
        {
            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody attacker = ref Bodies[i];
                if (!attacker.Active || attacker.AttackId < 0) continue;

                AttackTable table = Attacks.Get(attacker.AttackId);
                int frame = Tick - attacker.AttackStartTick;

                if (table == null || table.IsFinished(frame))
                {
                    attacker.AttackId = -1;
                    attacker.AttackHitMask = 0;
                    continue;
                }

                var basis = new FixBasis(attacker.Facing);

                // Root motion is baked too, so animation-driven movement stays deterministic.
                attacker.Position += basis.TransformDirection(table.RootDelta(frame));

                // The weapon leaving and coming back is baked from the animation events as well.
                if (frame == table.DisarmFrame) attacker.Unarmed = true;
                if (frame == table.RecallFrame) RecallThrownWeapons(i);
                if (frame == table.RearmFrame) attacker.Unarmed = false;

                ApplyAttackHitboxes(i, table, frame, basis);
                ApplyAttackSpawns(i, table, frame, basis);
            }
        }

        /// <summary>
        /// Fires the projectiles this attack throws (the boss's sword), baked from the SpawnAttack event.
        /// Each spawn lands on exactly one frame - frame advances by 1 per Step, so the equality hits once -
        /// and needs no dedupe: a rollback replays the whole swing from before the spawn, re-creating the
        /// projectile in the same slot. Position and direction come from the attacker's foot + facing, the
        /// same frame the hitboxes use, so every peer throws it identically.
        /// </summary>
        private void ApplyAttackSpawns(int attackerIndex, AttackTable table, int frame, FixBasis basis)
        {
            if (table.SpawnCount == 0) return;

            FixVector3 footPoint = FootPoint(Bodies[attackerIndex]);

            for (int s = 0; s < table.SpawnCount; s++)
            {
                if (table.SpawnFrame(s) != frame) continue;

                FixVector3 position = basis.TransformPoint(footPoint, table.SpawnOffset(s));

                // The thrown blade homes on the nearest player's CENTRE, read straight from its body. NOT
                // the baked muzzle forward: the live throw animation spins the boss, so origin.forward at
                // the release frame points ~180 off the target (the baked SpawnDir bears that out, local
                // ~-Z), and launching along it threw the sword away. And NOT the enemy's FaceTarget: that
                // is flattened to y=0 on the wire (NetSimBody), so reading its height would desync the
                // throw across peers, and it is not the ball's centre anyway. The player body position is
                // fully synced and IS the centre, so a full-3D aim at it pitches DOWN through the middle -
                // from a tall boss's raised (~4 m) hand - instead of grazing the top and missing. SpawnDir
                // stays baked in the asset for a later authored-spread pass (fans, projectile + melee).
                // A sweeping spell (the flame wave) instead leaves along the baked muzzle direction, so the
                // fan follows the hand through the animation exactly as the live spawner's origin did.
                FixVector3 aim;
                if (Projectiles.Get(table.SpawnKind(s)).AimAtTarget)
                {
                    int target = NearestPlayer(position);
                    aim = target >= 0 ? Bodies[target].Position - position : FixVector3.Zero;
                }
                else
                {
                    aim = basis.TransformDirection(table.SpawnDir(s));
                }
                // No player (or aim collapses to zero): fall back to the boss's facing, which is turned
                // toward the target anyway, so the sword still leaves forward rather than backward.
                FixVector3 dir = aim.SqrMagnitude == Fix64.Zero ? basis.Forward : aim.Normalized;

                SimBody projectile = MakeProjectile(position, dir, table.SpawnKind(s));
                // Tag it with the thrower so it does not collide with the boss it spawns INSIDE of (the
                // muzzle sits in the raised hand, deep in the swing's arm hurtbox). See ResolvePair.
                projectile.Owner = attackerIndex;
                AddBody(projectile);
            }
        }

        /// <summary>
        /// Nearest active player to a point, by flat distance. Deterministic - the lowest slot breaks ties -
        /// so every peer aims a thrown projectile at the same player from the same synced positions.
        /// </summary>
        private int NearestPlayer(FixVector3 from)
        {
            int best = -1;
            Fix64 bestSqr = Fix64.Zero;

            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active || body.Kind != BodyKind.Player) continue;

                Fix64 sqr = (body.Position - from).Flat.SqrMagnitude;
                if (best < 0 || sqr < bestSqr) { bestSqr = sqr; best = i; }
            }

            return best;
        }

        private void ApplyAttackHitboxes(int attackerIndex, AttackTable table, int frame, FixBasis basis)
        {
            // Hitboxes are placed from the attacker's foot point, because that is the ground-referenced
            // frame the baker recorded them in. The body Position is the sphere centre, one radius up.
            FixVector3 footPoint = FootPoint(Bodies[attackerIndex]);

            // Each new hit window may land again, like the live collider being re-enabled.
            if (table.OpensHitWindow(frame)) Bodies[attackerIndex].AttackHitMask = 0;

            for (int sphere = 0; sphere < table.SphereCount; sphere++)
            {
                if (!table.IsLive(frame, sphere)) continue;

                FixVector3 center = basis.TransformPoint(footPoint, table.LocalOffset(frame, sphere));
                Fix64 radius = table.Radius(sphere);

                for (int t = 0; t < Bodies.Length; t++)
                {
                    if (t == attackerIndex) continue;

                    ref SimBody target = ref Bodies[t];
                    if (!target.Active || target.Kind != BodyKind.Player) continue;

                    ulong bit = 1UL << (t & 63);
                    if ((Bodies[attackerIndex].AttackHitMask & bit) != 0) continue;

                    Fix64 reach = radius + target.Radius;
                    if ((target.Position - center).SqrMagnitude >= reach * reach) continue;

                    Bodies[attackerIndex].AttackHitMask |= bit;
                    ApplyAttackHit(ref target, center, basis);

                    // The damage of the live collider this sphere came from (sword 30, trample 20, kick 15).
                    Fix64 damage = table.Damage(sphere);
                    DealDamage(t, damage > Fix64.Zero ? damage : SimConfig.AttackDamage);
                }
            }
        }

        /// <summary>
        /// The point on the ground under the body's centre. The baker records hitbox offsets from the
        /// rig's foot on the ground, so this is the matching origin for placing them.
        /// </summary>
        public static FixVector3 FootPoint(in SimBody body) =>
            new FixVector3(body.Position.X, body.Position.Y - body.Radius, body.Position.Z);

        private static void ApplyAttackHit(ref SimBody target, FixVector3 hitCenter, FixBasis basis)
        {
            // Shove away from the hitbox; fall back to the attacker's facing when dead centre.
            FixVector3 away = (target.Position - hitCenter).Flat;
            FixVector3 direction = away.SqrMagnitude == Fix64.Zero ? basis.Forward : away.Normalized;

            target.Velocity += direction * SimConfig.AttackKnockback;
        }

        /// <summary>
        /// Derived from the fastest body, so every peer picks the same count from the same state.
        /// Making this a tunable would let two machines integrate differently and desync silently.
        /// </summary>
        private int RequiredSubsteps()
        {
            Fix64 fastest = Fix64.Zero;

            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active || body.InvMass == Fix64.Zero || body.AttachedTo >= 0) continue;

                fastest = Fix64.Max(fastest, body.Velocity.SqrMagnitude);
            }

            if (fastest == Fix64.Zero) return 1;

            // Aim for at most half the smallest radius of travel per substep.
            Fix64 travel = Fix64.Sqrt(fastest) * SimConfig.DeltaTime;
            Fix64 limit = SimConfig.SmallestRadius * Fix64.Half;

            int substeps = 1;
            while (substeps < SimConfig.MaxSubsteps && travel / Fix64.FromInt(substeps) > limit)
                substeps++;

            return substeps;
        }

        /// <summary>
        /// Moves each enemy toward its target and turns it to face. Enemies are kinematic (InvMass 0),
        /// so this is their only source of motion; contacts still push players off them. Pure function
        /// of body state, so it runs identically on the server and on any client holding the same intent.
        /// </summary>
        private void ExecuteEnemyLocomotion()
        {
            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active || body.Kind != BodyKind.Enemy) continue;

                if (body.HasFaceTarget && MayTurn(body))
                    body.Facing = new FixBasis(body.Facing).TurnToward(body.FaceTarget - body.Position, SimConfig.TurnRate).Forward;

                // While attacking, the baked root motion drives movement; ignore the walk target.
                if (body.AttackId >= 0 || !body.HasMoveTarget)
                {
                    EaseGaitToRest(ref body);
                    continue;
                }

                FixVector3 toTarget = (body.MoveTarget - body.Position).Flat;
                Fix64 distance = toTarget.Magnitude;

                if (distance <= SimConfig.EnemyArriveDistance)
                {
                    body.HasMoveTarget = false;
                    EaseGaitToRest(ref body);
                    continue;
                }

                Fix64 step = body.MoveSpeed * SimConfig.DeltaTime;
                FixVector3 move = distance <= step ? toTarget : toTarget.Normalized * step;

                body.Position += move;
                ClampToArena(ref body);

                // Stride is per enemy type: it comes from the same baked body as the gait poses, so each
                // character's legs cycle at the pace its own walk clip wants. Old bakes fall back to global.
                Fix64 stride = Hurtboxes.Get(body.HurtboxId)?.StrideLength ?? SimConfig.StrideLength;
                AdvanceGait(ref body, move.Magnitude, stride);
            }
        }

        /// <summary>Walk cycle advances with distance, so the stride matches the movement and feet do not slide.</summary>
        private static void AdvanceGait(ref SimBody body, Fix64 distanceMoved, Fix64 strideLength)
        {
            body.GaitPhase += distanceMoved / strideLength;

            // Wrap into [0, 1) with integer subtraction; no modulo needed since it advances gradually.
            while (body.GaitPhase >= Fix64.One) body.GaitPhase -= Fix64.One;
        }

        /// <summary>
        /// When the enemy stops, ease the phase back to rest (0) instead of freezing mid-stride. Moves to
        /// whichever end of the cycle is nearer, so it finishes the step it was on.
        /// </summary>
        private static void EaseGaitToRest(ref SimBody body)
        {
            if (body.GaitPhase == Fix64.Zero) return;

            Fix64 rate = SimConfig.GaitReturnRate * SimConfig.DeltaTime;

            if (body.GaitPhase > Fix64.Half)
            {
                // Nearer the top of the cycle: finish it, wrapping past 1 back to 0.
                body.GaitPhase += rate;
                if (body.GaitPhase >= Fix64.One) body.GaitPhase = Fix64.Zero;
            }
            else
            {
                body.GaitPhase -= rate;
                if (body.GaitPhase < Fix64.Zero) body.GaitPhase = Fix64.Zero;
            }
        }

        /// <summary>
        /// Outside an attack a body may always turn. Mid-attack it may only turn inside the windows the
        /// animator authored with CanRotate events, so a committed swing cannot be steered onto a player
        /// who dodged it.
        /// </summary>
        private bool MayTurn(in SimBody body)
        {
            if (body.AttackId < 0) return true;

            AttackTable table = Attacks.Get(body.AttackId);
            return table == null || table.CanRotate(Tick - body.AttackStartTick);
        }

        private static void ClampToArena(ref SimBody body)
        {
            FixVector3 radial = body.Position.Flat;
            Fix64 distance = radial.Magnitude;
            Fix64 maxDistance = SimConfig.ArenaRadius - body.Radius;

            if (distance <= maxDistance || distance == Fix64.Zero) return;

            FixVector3 clamped = radial.Normalized * maxDistance;
            body.Position = new FixVector3(clamped.X, body.Position.Y, clamped.Z);
        }

        private void ApplyInputs(SimInput[] inputsByOwner)
        {
            for (int i = 0; i < Bodies.Length; i++)
            {
                if (fireCooldown[i] > 0) fireCooldown[i]--;

                ref SimBody body = ref Bodies[i];
                if (!body.Active || body.Kind != BodyKind.Player) continue;
                if (body.Owner < 0 || body.Owner >= inputsByOwner.Length) continue;

                ApplyPlayerInput(ref body, i, inputsByOwner[body.Owner]);
            }
        }

        private void ApplyPlayerInput(ref SimBody body, int index, in SimInput input)
        {
            FixVector3 moveDir = ResolveMoveDirection(body, input);

            bool grounded = TryGroundNormal(body, out FixVector3 groundNormal);

            // Torque drives the ball; friction at the ground turns spin into motion.
            // Rolling a sphere about Cross(up, dir) moves it along dir. Like the live PlayerMovement.Movement,
            // only on the ground: there is no air control.
            if (grounded)
            {
                Fix64 spinBefore = body.AngularVelocity.Magnitude;
                FixVector3 torqueAxis = FixVector3.Cross(FixVector3.Up, moveDir);
                body.AngularVelocity += torqueAxis * (SimConfig.TorqueAccel * SimConfig.DeltaTime);

                // The cap limits SELF-PROPULSION, not momentum you already carry. Clamping the raw magnitude
                // also killed knockbacks: a ram or shove that spins the ball past the cap (so traction can roll
                // it fast) would be dragged straight back to walking speed. So never clamp below the spin the
                // body already had - input just cannot push past the cap on its own.
                Fix64 ceiling = Fix64.Max(SimConfig.MaxAngularSpeed, spinBefore);
                if (body.AngularVelocity.Magnitude > ceiling)
                    body.AngularVelocity = body.AngularVelocity.Normalized * ceiling;
            }

            // Dash stamina regens every tick (capped) and gates the dash, so it cannot be spammed - mirrors
            // the live PlayerMovement's dashTimerCount. Part of the body state, so it rolls back cleanly.
            body.DashStamina += SimConfig.DashRegenPerSecond * SimConfig.DeltaTime;
            if (body.DashStamina > SimConfig.DashMaxStamina) body.DashStamina = SimConfig.DashMaxStamina;

            // The live jump spends the same stamina as the dash (PlayerMovement.Jump -> ConsumeStamina).
            if (input.Jump && grounded && body.DashStamina >= SimConfig.DashCost)
            {
                body.DashStamina -= SimConfig.DashCost;
                body.Velocity = new FixVector3(body.Velocity.X, SimConfig.JumpSpeed, body.Velocity.Z);
            }

            if (input.Dash && moveDir.SqrMagnitude > Fix64.Zero && body.DashStamina >= SimConfig.DashCost)
            {
                body.DashStamina -= SimConfig.DashCost;

                // Grounded: dash ALONG the surface (project the direction onto the ground plane), so
                // dashing uphill carries you up the ramp instead of ramming into it and stalling. Airborne:
                // plain horizontal dash.
                FixVector3 dashDir = moveDir;
                if (grounded)
                {
                    FixVector3 projected = moveDir - groundNormal * FixVector3.Dot(moveDir, groundNormal);
                    if (projected.SqrMagnitude > Fix64.Zero) dashDir = projected.Normalized;
                }
                body.Velocity += dashDir * SimConfig.DashSpeed;
            }

            if (input.Fire && fireCooldown[index] == 0)
            {
                fireCooldown[index] = SimConfig.FireCooldownTicks;
                FixVector3 aim = new FixVector3(input.AimX, Fix64.Zero, input.AimY);
                SpawnProjectile(body, aim, moveDir);
            }
        }

        /// <summary>
        /// Turns stick input into a world direction. With a fixed camera the mapping must be constant,
        /// or "forward" quietly changes meaning as the player moves around the arena.
        /// </summary>
        private static FixVector3 ResolveMoveDirection(in SimBody body, in SimInput input)
        {
            FixVector3 raw;

            if (SimConfig.Frame == MovementFrame.WorldAxis)
            {
                // D -> +X, W -> +Z, always.
                raw = new FixVector3(input.MoveX, Fix64.Zero, input.MoveY);
            }
            else
            {
                FixVector3 radial = body.Position.Flat;
                FixVector3 radialDir = radial.SqrMagnitude == Fix64.Zero
                    ? new FixVector3(Fix64.One, Fix64.Zero, Fix64.Zero)
                    : radial.Normalized;
                FixVector3 tangentDir = FixVector3.Cross(FixVector3.Up, radialDir);

                raw = tangentDir * -input.MoveX + radialDir * -input.MoveY;
            }

            return raw.SqrMagnitude > Fix64.Zero ? raw.Normalized : FixVector3.Zero;
        }

        private void SpawnProjectile(in SimBody shooter, FixVector3 aim, FixVector3 moveDir)
        {
            // Fire where the owner is aiming (their cursor). With no aim, fall back to where they are
            // steering, then to the way they are drifting, so a shot always has a heading.
            FixVector3 dir = aim.Flat;
            if (dir.SqrMagnitude == Fix64.Zero) dir = moveDir;
            if (dir.SqrMagnitude == Fix64.Zero) dir = shooter.Velocity.Flat.Normalized;
            if (dir.SqrMagnitude == Fix64.Zero) dir = new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.One);
            dir = dir.Normalized;

            // Alternating projectile kinds keep the mass/restitution contrast exercised by the harness.
            ProjectileKind kind = (NextRandom() & 1u) == 0u ? ProjectileKind.Rock : ProjectileKind.Fireball;

            // Leave from the muzzle above the player (not its centre), nudged forward so it clears the body.
            FixVector3 spawn = shooter.Position
                + FixVector3.Up * SimConfig.MuzzleHeight
                + dir * (ProjectileRadius(kind) + Fix64.FromFloat(0.05f));

            AddBody(MakeProjectile(spawn, dir, kind));
        }

        /// <summary>
        /// Builds a projectile body of the given kind, launched along <paramref name="dir"/> (unit). Shared
        /// by the player's shot and the boss's baked attack spawns so the projectile configs live in one
        /// place. A Sword is Sticky - it lodges into whatever it hits, matching the live thrown blade.
        /// </summary>
        private SimBody MakeProjectile(FixVector3 position, FixVector3 dir, ProjectileKind kind)
        {
            ProjectileConfig config = Projectiles.Get(kind);

            return new SimBody
            {
                Kind = BodyKind.Projectile,
                ProjectileKind = kind,
                Position = position,
                Velocity = dir * config.Speed,
                Radius = config.Radius,
                InvMass = config.InvMass,
                Restitution = config.Restitution,
                Friction = SimConfig.ProjectileFriction,
                Owner = -1,
                Lifetime = config.LifetimeTicks,
                Sticky = config.Sticky,
                AttachedTo = -1,
            };
        }

        private Fix64 ProjectileRadius(ProjectileKind kind) => Projectiles.Get(kind).Radius;

        private void Integrate(Fix64 delta)
        {
            // Unity's drag model: v *= max(0, 1 - drag * dt).
            Fix64 linearFactor = Fix64.Max(Fix64.Zero, Fix64.One - SimConfig.LinearDamping * delta);
            Fix64 angularFactor = Fix64.Max(Fix64.Zero, Fix64.One - SimConfig.AngularDamping * delta);

            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active || body.InvMass == Fix64.Zero) continue;

                // A stuck sword rides its host (or sits frozen in scenery); no motion to integrate.
                if (body.AttachedTo >= 0 || body.StuckToWorld) continue;

                Fix64 gravity = body.Kind == BodyKind.Projectile
                    ? SimConfig.Gravity * Projectiles.Get(body.ProjectileKind).GravityScale
                    : SimConfig.Gravity;
                body.Velocity += new FixVector3(Fix64.Zero, gravity * delta, Fix64.Zero);

                body.Velocity *= linearFactor;
                body.AngularVelocity *= angularFactor;

                body.Position += body.Velocity * delta;
            }
        }

        /// <summary>
        /// Is the body standing on something it could jump off? On the flat fallback that is just "foot at
        /// ground level". On real terrain it is a geometric probe: look for a triangle within a radius-plus-
        /// skin of the centre whose face tilts upward (a floor or walkable slope, not a wall or ceiling).
        /// Stateless and a pure function of position, so the server and the client decide the jump the same
        /// way - and it reads the actual surface, so a raised floor or a slope grounds the player just like
        /// y=0 used to. Straight-down height checks broke here: on a slope the ball's lowest point sits
        /// above the ground directly beneath it, so a fixed height tolerance failed exactly where the old
        /// code passed by luck.
        /// </summary>
        private bool IsGrounded(in SimBody body) => TryGroundNormal(body, out _);

        /// <summary>
        /// If the body is on a floor or walkable slope, returns true and the surface normal (the most
        /// upward one, if several triangles are in reach). Used for both the jump check and the rolling
        /// traction. Flat fallback reports straight up.
        /// </summary>
        private bool TryGroundNormal(in SimBody body, out FixVector3 normal)
        {
            normal = FixVector3.Up;

            if (Mesh == null)
                return body.Position.Y - body.Radius <= SimConfig.GroundY + SimConfig.GroundProbeSkin;

            Fix64 reach = body.Radius + SimConfig.GroundProbeSkin;
            int count = Mesh.GatherCandidates(body.Position, reach, meshCandidates);

            bool found = false;
            Fix64 bestY = SimConfig.GroundNormalMinY;
            for (int k = 0; k < count; k++)
            {
                if (Mesh.SphereContact(meshCandidates[k], body.Position, reach, out FixVector3 n, out Fix64 _)
                    && n.Y > bestY)
                {
                    bestY = n.Y;
                    normal = n;
                    found = true;
                }
            }

            return found;
        }

        /// <summary>
        /// Arcade traction, once per tick after contacts have settled. Physical friction can only grip as
        /// hard as gravity presses the ball down, so a hard input spins it faster than the ground catches
        /// and it peels out. This removes a slice (SimConfig.RollGrip) of the leftover contact slip, using
        /// the same impulse that friction does - split between linear and angular - so acceleration is
        /// untouched and only the wheelspin disappears. Airborne bodies and the bounce (normal) direction
        /// are never touched.
        /// </summary>
        /// <summary>
        /// PhysX caps a Rigidbody's spin at maxAngularVelocity (7 rad/s, the live ball's value) after every
        /// step, whatever put it there. That cap is why a live dash or shove dies out so fast: friction keeps
        /// converting the extra speed into spin the cap then throws away, until the ball is just rolling at
        /// 7 * radius. The input-side cap alone never clamped spin the ball already carried, so dashes and
        /// rams coasted far further than in the original game (measured by the parity probe).
        /// </summary>
        private void ClampPlayerSpin()
        {
            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active || body.Kind != BodyKind.Player) continue;
                if (body.AngularVelocity.Magnitude > SimConfig.MaxAngularSpeed)
                    body.AngularVelocity = body.AngularVelocity.Normalized * SimConfig.MaxAngularSpeed;
            }
        }

        private void ApplyTraction()
        {
            if (SimConfig.RollGrip == Fix64.Zero) return;

            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active || body.InvMass == Fix64.Zero) continue;
                if (!TryGroundNormal(body, out FixVector3 normal)) continue;

                FixVector3 contact = -normal * body.Radius;
                FixVector3 contactVel = body.Velocity + FixVector3.Cross(body.AngularVelocity, contact);
                FixVector3 tangentVel = contactVel - normal * FixVector3.Dot(contactVel, normal);
                if (tangentVel.SqrMagnitude == Fix64.Zero) continue;

                FixVector3 tangent = tangentVel.Normalized;
                Fix64 angular = body.InvInertia * body.Radius * body.Radius;
                Fix64 tangentMass = body.InvMass + angular;
                if (tangentMass == Fix64.Zero) continue;

                Fix64 j = -FixVector3.Dot(contactVel, tangent) / tangentMass * SimConfig.RollGrip;
                FixVector3 impulse = tangent * j;

                body.Velocity += impulse * body.InvMass;
                body.AngularVelocity += FixVector3.Cross(contact, impulse) * body.InvInertia;
            }
        }

        private void ResolveContacts()
        {
            for (int a = 0; a < Bodies.Length; a++)
            {
                if (!Bodies[a].Active) continue;

                for (int b = a + 1; b < Bodies.Length; b++)
                {
                    if (!Bodies[b].Active) continue;
                    if (Bodies[a].InvMass == Fix64.Zero && Bodies[b].InvMass == Fix64.Zero) continue;

                    ResolvePair(a, b);
                }
            }
        }

        /// <summary>Sphere vs sphere: exact and analytic, no manifold, no SAT.</summary>
        private void ResolvePair(int ia, int ib)
        {
            ref SimBody a = ref Bodies[ia];
            ref SimBody b = ref Bodies[ib];

            // Something already lodged in a host must not keep colliding with it.
            if (a.AttachedTo == ib || b.AttachedTo == ia) return;

            // Boss spells are triggers: they touch, they hurt, they never push.
            if (IsTrigger(a) || IsTrigger(b))
            {
                ResolveTrigger(ia, ib);
                return;
            }

            // A blade frozen in scenery cannot be moved, but it is not nothing: the length standing proud
            // of the surface is an obstacle to roll into.
            if (a.StuckToWorld || b.StuckToWorld)
            {
                if (a.StuckToWorld && b.Kind == BodyKind.Player) PushOffLodgedBlade(ib, ia);
                else if (b.StuckToWorld && a.Kind == BodyKind.Player) PushOffLodgedBlade(ia, ib);
                return;
            }

            // A projectile never collides with the body that launched it. The boss's thrown sword spawns in
            // the raised hand - inside its own swinging-arm hurtbox - and would otherwise be batted off
            // course (measured: knocked upward, never reaching the player) the instant it appears. Mirrors
            // the live StopProjectileWhenCollide skipping other.transform.root == origin.
            if ((a.Kind == BodyKind.Projectile && a.Owner == ib) ||
                (b.Kind == BodyKind.Projectile && b.Owner == ia)) return;

            // A baked body is a handful of spheres, not one big one, so a player can roll past an
            // outstretched arm instead of bouncing off an invisible bubble around the whole boss.
            if (TryResolveAgainstHurtbox(ia, ib) || TryResolveAgainstHurtbox(ib, ia)) return;

            FixVector3 delta = b.Position - a.Position;
            Fix64 sqrDistance = delta.SqrMagnitude;
            Fix64 contactDistance = a.Radius + b.Radius;

            if (sqrDistance >= contactDistance * contactDistance || sqrDistance == Fix64.Zero) return;

            Fix64 distance = Fix64.Sqrt(sqrDistance);
            FixVector3 normal = delta / distance;
            Fix64 penetration = contactDistance - distance;

            if (TryStick(ia, ib) || TryStick(ib, ia)) return;

            ApplyRamDamage(ia, ib, normal);
            ApplyContact(ref a, ref b, normal, penetration);
        }

        /// <summary>
        /// Resolves a moving body against a baked multi-sphere body. Only handles the case where the
        /// hurtbox owner is immovable (enemies are), which removes all the two-way mass bookkeeping:
        /// the mover takes the whole impulse and the body does not budge.
        /// </summary>
        private bool TryResolveAgainstHurtbox(int ownerIndex, int moverIndex)
        {
            if (Bodies[ownerIndex].InvMass != Fix64.Zero) return false; // not the immovable case

            // While attacking, the body follows the swing (per-frame hurtbox); otherwise the static
            // body pose. Same footPoint + facing frame either way, so the mover collides against whatever
            // the boss's body is doing right now.
            AttackTable attack = Bodies[ownerIndex].AttackId >= 0
                ? Attacks.Get(Bodies[ownerIndex].AttackId)
                : null;
            int attackFrame = attack != null ? Tick - Bodies[ownerIndex].AttackStartTick : -1;
            bool usePerFrame = attack != null && attack.HasHurtbox && !attack.IsFinished(attackFrame);

            HurtboxSet set = usePerFrame ? null : Hurtboxes.Get(Bodies[ownerIndex].HurtboxId);
            int sphereCount = usePerFrame ? attack.HurtboxSphereCount : (set?.Spheres.Length ?? 0);
            if (sphereCount == 0) return false;

            if (Bodies[moverIndex].InvMass == Fix64.Zero) return true; // nothing can move; still handled

            // Walking body follows the gait cycle (phase 0 == rest pose); still body is that rest pose.
            bool useGait = !usePerFrame && set.HasGait;
            Fix64 gaitPhase = Bodies[ownerIndex].GaitPhase;

            FixVector3 footPoint = FootPoint(Bodies[ownerIndex]);
            var basis = new FixBasis(Bodies[ownerIndex].Facing);

            // Cheap rejection for the static body; per-frame and gait bodies are a few spheres, so their
            // own per-sphere rejects are enough.
            if (!usePerFrame && !useGait)
            {
                FixVector3 boundsCentre = footPoint + FixVector3.Up * set.BoundingHeight;
                Fix64 boundsReach = set.BoundingRadius + Bodies[moverIndex].Radius;
                if ((Bodies[moverIndex].Position - boundsCentre).SqrMagnitude >= boundsReach * boundsReach) return true;
            }

            for (int i = 0; i < sphereCount; i++)
            {
                FixVector3 offset;
                Fix64 radius;
                if (usePerFrame) { offset = attack.HurtboxOffset(attackFrame, i); radius = attack.HurtboxRadius(i); }
                else if (useGait) { offset = set.GaitOffset(gaitPhase, i); radius = set.Spheres[i].Radius; }
                else { offset = set.Spheres[i].Offset; radius = set.Spheres[i].Radius; }

                FixVector3 partCentre = basis.TransformPoint(footPoint, offset);

                FixVector3 delta = Bodies[moverIndex].Position - partCentre;
                Fix64 sqrDistance = delta.SqrMagnitude;
                Fix64 contactDistance = radius + Bodies[moverIndex].Radius;

                if (sqrDistance >= contactDistance * contactDistance || sqrDistance == Fix64.Zero) continue;

                Fix64 distance = Fix64.Sqrt(sqrDistance);
                FixVector3 normal = delta / distance;

                ApplyRamDamageAgainstPart(moverIndex, ownerIndex, normal);
                PushOffImmovable(moverIndex, normal, contactDistance - distance);
            }

            return true;
        }

        /// <summary>Impulse and separation for a body bouncing off something that cannot move.</summary>
        private void PushOffImmovable(int moverIndex, FixVector3 normal, Fix64 penetration)
        {
            ref SimBody mover = ref Bodies[moverIndex];

            Fix64 normalSpeed = FixVector3.Dot(mover.Velocity, normal);
            if (normalSpeed < Fix64.Zero)
            {
                Fix64 restitution = mover.Restitution;
                if (Fix64.Abs(normalSpeed) < SimConfig.RestitutionThreshold) restitution = Fix64.Zero;

                mover.Velocity -= normal * ((Fix64.One + restitution) * normalSpeed);
            }

            Fix64 corrected = penetration - SimConfig.PenetrationSlop;
            if (corrected > Fix64.Zero)
                mover.Position += normal * (corrected * SimConfig.PenetrationCorrection);
        }

        /// <summary>Ram damage against one part of a baked body; same rules as the plain sphere case.</summary>
        private void ApplyRamDamageAgainstPart(int moverIndex, int ownerIndex, FixVector3 normal)
        {
            if (Bodies[moverIndex].Kind != BodyKind.Player) return;
            if (Bodies[ownerIndex].Kind != BodyKind.Enemy) return;

            ulong bit = 1UL << (moverIndex & 63);
            if ((Bodies[ownerIndex].DamagedByMask & bit) != 0) return;

            // Normal points from the part toward the mover, so closing means moving against it.
            Fix64 closingSpeed = -FixVector3.Dot(Bodies[moverIndex].Velocity, normal);
            if (closingSpeed < SimConfig.RamMinSpeed) return;

            Bodies[ownerIndex].DamagedByMask |= bit;
            Fix64 damage = (closingSpeed - SimConfig.RamMinSpeed) * SimConfig.RamDamagePerSpeed;
            DealDamage(ownerIndex, damage);
            RegisterThreat(moverIndex, damage);
        }

        /// <summary>
        /// The player is a rock: hitting something hard enough IS the attack. Damage comes from the
        /// closing speed the solver already computes, on the server's own numbers - the live game
        /// trusted a velocity the client reported, which was the one real authority hole in it.
        /// </summary>
        private void ApplyRamDamage(int ia, int ib, FixVector3 normal)
        {
            int attacker, victim;

            if (Bodies[ia].Kind == BodyKind.Player && Bodies[ib].Kind == BodyKind.Enemy)
            {
                attacker = ia;
                victim = ib;
            }
            else if (Bodies[ib].Kind == BodyKind.Player && Bodies[ia].Kind == BodyKind.Enemy)
            {
                attacker = ib;
                victim = ia;
            }
            else
            {
                return;
            }

            ulong bit = 1UL << (attacker & 63);
            if ((Bodies[victim].DamagedByMask & bit) != 0) return;

            // Closing speed along the contact normal: a glancing roll-by should not hit like a charge.
            FixVector3 relative = Bodies[ib].Velocity - Bodies[ia].Velocity;
            Fix64 closingSpeed = -FixVector3.Dot(relative, normal);
            if (closingSpeed < SimConfig.RamMinSpeed) return;

            Bodies[victim].DamagedByMask |= bit;

            Fix64 damage = (closingSpeed - SimConfig.RamMinSpeed) * SimConfig.RamDamagePerSpeed;
            DealDamage(victim, damage);
            RegisterThreat(attacker, damage);
        }

        /// <summary>Applies damage and deactivates the body when it runs out. No-op if it has no health.</summary>
        public void DealDamage(int bodyIndex, Fix64 amount)
        {
            ref SimBody body = ref Bodies[bodyIndex];
            if (!body.Active || body.MaxHealth == Fix64.Zero || amount <= Fix64.Zero) return;

            body.Health -= amount;
            if (body.Health <= Fix64.Zero)
            {
                body.Health = Fix64.Zero;
                body.Active = false;
                return;
            }

            // Survived the hit: enemies bank poise toward a stagger.
            if (body.Kind == BodyKind.Enemy) AccumulatePoiseAndMaybeStagger(ref body, amount);
        }

        /// <summary>
        /// Adds the just-dealt damage to the enemy's poise and staggers it once the total crosses the
        /// threshold - but ONLY on a frame its attack allows (or when it is not attacking). On an armored
        /// frame the poise keeps building and cashes in the moment the window opens, mirroring the live
        /// EnemyHealth. A stagger cancels the swing, stuns for a spell, and resets the poise.
        /// </summary>
        private void AccumulatePoiseAndMaybeStagger(ref SimBody body, Fix64 amount)
        {
            body.PoiseDamage += amount;
            if (body.PoiseDamage <= SimConfig.EnemyMaxPoise) return;

            bool staggerable = true;
            if (body.AttackId >= 0)
            {
                AttackTable table = Attacks.Get(body.AttackId);
                staggerable = table == null || table.CanStagger(Tick - body.AttackStartTick);
            }
            if (!staggerable) return; // armored: leave the poise banked for when the window opens

            body.AttackId = -1;
            body.AttackHitMask = 0;
            body.StaggerTimer = SimConfig.StaggerDurationTicks;
            body.AiState = EnemyState.Staggered;
            body.PoiseDamage = Fix64.Zero;
        }

        /// <summary>
        /// The boss's sword lodges into its target instead of bouncing. This is plain body state, so a
        /// mispredicted stick is undone by rollback for free - no bespoke reconciliation needed.
        /// </summary>
        private bool TryStick(int projectileIndex, int hostIndex)
        {
            ref SimBody projectile = ref Bodies[projectileIndex];
            ref SimBody host = ref Bodies[hostIndex];

            if (!projectile.Sticky || projectile.AttachedTo >= 0) return false;
            if (host.Kind != BodyKind.Player) return false;

            projectile.AttachedTo = hostIndex;

            // Bury the blade toward the ball's CENTRE so it reads as stuck IN the player, not floating at
            // the skin where the sphere first touched (a hit lands one blade + one ball radius out - a
            // quarter-metre clear of the surface). Keep the impact direction, set the depth so the sword
            // sphere tucks fully inside the ball.
            FixVector3 toBlade = projectile.Position - host.Position;
            Fix64 dist = toBlade.Magnitude;
            FixVector3 unit = dist > Fix64.Zero ? toBlade / dist
                : projectile.Velocity.SqrMagnitude > Fix64.Zero ? projectile.Velocity.Normalized
                : new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.One);
            ProjectileConfig config = Projectiles.Get(projectile.ProjectileKind);
            projectile.AttachOffset = unit * Fix64.Max(host.Radius - config.BodyEmbedDepth, Fix64.Zero);
            projectile.Position = host.Position + projectile.AttachOffset;

            // The blade lies along its FLIGHT, not along the ball's radius - an off-centre hit lodges at an
            // angle to the radius, and using the radial direction put the gameplay blade at an angle to the
            // drawn one. Pointing from the buried tip back out toward the hilt.
            projectile.BladeDirection = projectile.Velocity.SqrMagnitude > Fix64.Zero
                ? -projectile.Velocity.Normalized
                : unit;

            projectile.AttachTicksLeft = config.LifetimeTicks;
            projectile.Velocity = FixVector3.Zero;
            projectile.AngularVelocity = FixVector3.Zero;

            // The blade hurts on the way in, once. TryStick only succeeds on first contact (the AttachedTo
            // guard above), so this fires exactly once per throw, matching the live sword's single hit.
            DealDamage(hostIndex, config.Damage);

            return true;
        }

        /// <summary>
        /// Freezes a thrown blade where it struck the static world: sink it a little past the contact so it
        /// buries instead of perching on the tip, kill its motion, and start the same despawn countdown a
        /// body stick uses. Pure body state, so a mispredicted world-stick is undone by rollback for free.
        /// </summary>
        private void EmbedInWorld(ref SimBody body, FixVector3 normal, Fix64 penetration)
        {
            // Land at a CONSISTENT depth, not "wherever the fast blade punched to". The normal points out
            // of the surface: +normal*penetration reaches the skin (undoing the overpenetration), then a
            // fixed bite in. So a slow graze and a 75 m/s slam bury the same amount, never over-deep.
            ProjectileConfig config = Projectiles.Get(body.ProjectileKind);
            body.Position += normal * (penetration - config.EmbedDepth);

            // Which way the blade points OUT of the surface - opposite the way it flew in - so the length
            // left standing proud can be collided with, and so the gizmo draws the same line the model does.
            body.BladeDirection = body.Velocity.SqrMagnitude > Fix64.Zero ? -body.Velocity.Normalized : normal;

            body.Velocity = FixVector3.Zero;
            body.AngularVelocity = FixVector3.Zero;
            body.StuckToWorld = true;
            body.AttachTicksLeft = config.LifetimeTicks;
        }

        /// <summary>Stuck bodies ride their host (or sit frozen in scenery), then VANISH IN PLACE when the
        /// timer runs out (the blade does not fall off). The despawn tick is the same on every peer, so a
        /// client can hang the sword's despawn VFX on it (its view's Release) and stay in sync.</summary>
        private void FollowAttachments()
        {
            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active) continue;

                // Lodged in the static world: nothing to follow, just count down to the vanish.
                if (body.StuckToWorld)
                {
                    if (--body.AttachTicksLeft <= 0) body.Active = false;
                    continue;
                }

                if (body.AttachedTo < 0) continue;

                ref SimBody host = ref Bodies[body.AttachedTo];
                if (!host.Active)
                {
                    Detach(ref body);
                    continue;
                }

                // The blade turns WITH the ball, like a dart stuck in a wheel. Rotating the offset by the
                // host's spin (offset += ω x offset * dt) then restoring its length keeps it on the ball's
                // surface without a quaternion or a single trig call, so every peer sweeps it identically.
                Fix64 attachRadius = Fix64.Max(
                    host.Radius - Projectiles.Get(body.ProjectileKind).BodyEmbedDepth, Fix64.Zero);
                FixVector3 spun = body.AttachOffset
                    + FixVector3.Cross(host.AngularVelocity, body.AttachOffset) * SimConfig.DeltaTime;
                Fix64 spunLength = spun.Magnitude;
                if (spunLength > Fix64.Zero && attachRadius > Fix64.Zero)
                    body.AttachOffset = spun / spunLength * attachRadius;

                // The blade turns rigidly, so its AXIS rides the same spin as its attach point.
                FixVector3 spunAxis = body.BladeDirection
                    + FixVector3.Cross(host.AngularVelocity, body.BladeDirection) * SimConfig.DeltaTime;
                Fix64 axisLength = spunAxis.Magnitude;
                if (axisLength > Fix64.Zero) body.BladeDirection = spunAxis / axisLength;

                body.Position = host.Position + body.AttachOffset;

                // ...and the part of it sticking out of the ball catches on the ground as it comes round.
                DragOnLodgedBlade(body.AttachedTo, body.Position, body.BladeDirection, body.ProjectileKind);

                body.AttachTicksLeft--;

                if (body.AttachTicksLeft <= 0) Detach(ref body);
            }
        }

        private static void Detach(ref SimBody body)
        {
            body.AttachedTo = -1;
            body.AttachTicksLeft = 0;
            body.Active = false;
        }

        /// <summary>
        /// The blade lodged in a rolling player is a spike on a wheel: once per revolution the protruding
        /// end swings down into the floor, props the ball up and scrubs its roll. That is the whole point of
        /// leaving a sword in someone - it should be a nuisance to carry, not decoration. Deterministic:
        /// only body state and the same static geometry every peer has.
        /// </summary>
        private void DragOnLodgedBlade(int hostIndex, FixVector3 tip, FixVector3 bladeDirection,
            ProjectileKind kind)
        {
            ref SimBody host = ref Bodies[hostIndex];
            if (host.InvMass == Fix64.Zero) return; // immovable hosts cannot be tripped
            if (bladeDirection.SqrMagnitude == Fix64.Zero) return;

            ProjectileConfig config = Projectiles.Get(kind);

            // Sample ALONG the blade, tip to hilt: on a real sword - metres long against a half-metre ball -
            // probing only the far end would let the whole middle of it sweep through the floor unnoticed.
            FixVector3 from = tip;
            FixVector3 to = tip + bladeDirection * config.BladeLength;

            bool digging = false;
            for (int sample = 0; sample <= config.BladeDragSamples && !digging; sample++)
            {
                FixVector3 point = from + (to - from) * (Fix64.FromInt(sample) / Fix64.FromInt(config.BladeDragSamples));
                digging = BladeHitsWorld(point, config.Radius, out _, out _);
            }

            if (!digging) return;

            // Scrub the roll, and ONLY that. It is tempting to also shove the ball up off the blade like an
            // ordinary contact, but a blade metres long points many metres through the floor, so the
            // "penetration" is huge and any fraction of it launches the ball skyward - it pole-vaults,
            // leaves the ground, and then cannot roll at all. A rigid blade would genuinely lever the ball
            // up like that; it is simply not the game we want. So the blade bites speed, never position,
            // which also keeps the response bounded however deep it happens to sweep.
            host.Velocity *= config.BladeGrip;
            host.AngularVelocity *= config.BladeGrip;
        }

        /// <summary>
        /// Bounces a player off the length of a scenery-lodged blade left standing above the surface. The
        /// buried sphere itself is under the floor and would never be touched, so the obstacle is modelled
        /// as one sphere over the protruding midsection, along the direction the blade points out. The blade
        /// cannot move, so only the player is pushed.
        /// </summary>
        private void PushOffLodgedBlade(int playerIndex, int bladeIndex)
        {
            FixVector3 direction = Bodies[bladeIndex].BladeDirection;
            if (direction.SqrMagnitude == Fix64.Zero) return;

            // Only what is left of the blade after the buried part stands proud, so a sword driven in to
            // the hilt is no obstacle at all while one that barely bit is.
            ProjectileConfig config = Projectiles.Get(Bodies[bladeIndex].ProjectileKind);
            Fix64 standing = config.BladeLength - config.EmbedDepth;
            if (standing <= Fix64.Zero) return;

            // Collide against the blade as the SEGMENT it is. A single sphere over the whole standing
            // length only works while that length is short; on a real sword it would be a boulder-sized
            // bubble around a thin blade.
            FixVector3 from = Bodies[bladeIndex].Position + direction * config.EmbedDepth;
            FixVector3 to = from + direction * standing;

            FixVector3 closest = ClosestPointOnSegment(from, to, Bodies[playerIndex].Position);
            FixVector3 delta = Bodies[playerIndex].Position - closest;
            Fix64 sqrDistance = delta.SqrMagnitude;
            Fix64 reach = config.Radius + Bodies[playerIndex].Radius;

            if (sqrDistance >= reach * reach || sqrDistance == Fix64.Zero) return;

            Fix64 distance = Fix64.Sqrt(sqrDistance);
            PushOffImmovable(playerIndex, delta / distance, reach - distance);
        }

        /// <summary>Nearest point to <paramref name="target"/> on the segment from a to b.</summary>
        private static FixVector3 ClosestPointOnSegment(FixVector3 a, FixVector3 b, FixVector3 target)
        {
            FixVector3 segment = b - a;
            Fix64 lengthSqr = segment.SqrMagnitude;
            if (lengthSqr == Fix64.Zero) return a;

            Fix64 t = FixVector3.Dot(target - a, segment) / lengthSqr;
            t = Fix64.Max(Fix64.Zero, Fix64.Min(Fix64.One, t));
            return a + segment * t;
        }

        /// <summary>
        /// Whether a sphere at <paramref name="point"/> is inside the static world, and how to get it out.
        /// Read-only version of the static contact tests, for probing with something that is not a body.
        /// </summary>
        private bool BladeHitsWorld(FixVector3 point, Fix64 radius, out FixVector3 normal, out Fix64 penetration)
        {
            if (Mesh != null)
            {
                int count = Mesh.GatherCandidates(point, radius, meshCandidates);
                for (int k = 0; k < count; k++)
                    if (Mesh.SphereContact(meshCandidates[k], point, radius, out normal, out penetration))
                        return true;

                normal = FixVector3.Up;
                penetration = Fix64.Zero;
                return false;
            }

            normal = FixVector3.Up;
            penetration = SimConfig.GroundY + radius - point.Y;
            return penetration > Fix64.Zero;
        }

        private void ResolveStaticContacts()
        {
            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active || body.InvMass == Fix64.Zero) continue;
                if (body.StuckToWorld) continue; // already lodged in scenery, frozen - do not re-resolve
                if (body.AttachedTo >= 0) continue; // riding a host; the host does its own collision

                // A trigger spell passes through the level, or vanishes on it if it is the kind that does.
                if (IsTrigger(body))
                {
                    if (Projectiles.Get(body.ProjectileKind).DestroyOnScenery && TouchesScenery(body))
                        body.Active = false;
                    continue;
                }

                if (Mesh != null) ResolveMesh(ref body);
                else
                {
                    ResolveGround(ref body);
                    ResolveArenaWall(ref body);
                }
            }
        }

        /// <summary>
        /// Resolves a dynamic body against the level triangles. Only the handful under the body's box are
        /// tested (broad phase); each real contact goes through the very same impulse response the flat
        /// ground used, so terrain feels identical to the old plane - it just is not flat any more.
        /// </summary>
        private void ResolveMesh(ref SimBody body)
        {
            int count = Mesh.GatherCandidates(body.Position, body.Radius, meshCandidates);
            for (int k = 0; k < count; k++)
            {
                // body.Position is re-read each time: ApplyStaticContact nudges it out, and the next
                // triangle should see where the body now is (matters on edges touching two faces).
                if (Mesh.SphereContact(meshCandidates[k], body.Position, body.Radius,
                        out FixVector3 normal, out Fix64 penetration))
                    ApplyStaticContact(ref body, normal, penetration);

                // A blade that just lodged is FINISHED - stop resolving. A floor is many triangles, and the
                // embedded sphere sits deep in all of them; letting the loop continue ran each one through
                // the ordinary contact path, whose penetration correction shoved the sword back out (and
                // sideways, on neighbouring faces with different normals). That is what made the lodged
                // depth erratic. One embed, then done.
                if (body.StuckToWorld) return;
            }
        }

        private void ResolveGround(ref SimBody body)
        {
            Fix64 penetration = SimConfig.GroundY + body.Radius - body.Position.Y;
            if (penetration <= Fix64.Zero) return;

            ApplyStaticContact(ref body, FixVector3.Up, penetration);
        }

        private void ResolveArenaWall(ref SimBody body)
        {
            FixVector3 radial = body.Position.Flat;
            Fix64 distanceFromAxis = radial.Magnitude;

            Fix64 penetration = distanceFromAxis + body.Radius - SimConfig.ArenaRadius;
            if (penetration <= Fix64.Zero || distanceFromAxis == Fix64.Zero) return;

            // Wall normal points back toward the arena centre.
            ApplyStaticContact(ref body, -(radial / distanceFromAxis), penetration);
        }

        /// <summary>
        /// Sits kinematic enemies on the terrain. They have no mass, so contacts never move them; instead
        /// their foot is snapped to the ground height under their current XZ. Without this they float at a
        /// fixed Y and clip through hills - the "feet under the floor" symptom of a sim with no terrain.
        /// </summary>
        private void GroundKinematicBodies()
        {
            if (Mesh == null) return;

            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active || body.Kind != BodyKind.Enemy) continue;

                Fix64 ground = Mesh.GroundHeightAt(body.Position.X, body.Position.Z, SimConfig.GroundY);
                body.Position = new FixVector3(body.Position.X, ground + body.Radius, body.Position.Z);
            }
        }

        /// <summary>
        /// Impulse response with Coulomb friction. The angular term is what turns spin into rolling,
        /// so the ball keeps the momentum feel instead of behaving like a sliding puck.
        /// </summary>
        private void ApplyContact(ref SimBody a, ref SimBody b, FixVector3 normal, Fix64 penetration)
        {
            Fix64 invMassSum = a.InvMass + b.InvMass;
            if (invMassSum == Fix64.Zero) return;

            FixVector3 contactA = normal * a.Radius;
            FixVector3 contactB = -normal * b.Radius;

            FixVector3 velocityA = a.Velocity + FixVector3.Cross(a.AngularVelocity, contactA);
            FixVector3 velocityB = b.Velocity + FixVector3.Cross(b.AngularVelocity, contactB);
            FixVector3 relative = velocityB - velocityA;

            Fix64 normalSpeed = FixVector3.Dot(relative, normal);
            if (normalSpeed > Fix64.Zero) return; // already separating

            Fix64 restitution = Fix64.Max(a.Restitution, b.Restitution);
            if (Fix64.Abs(normalSpeed) < SimConfig.RestitutionThreshold) restitution = Fix64.Zero;

            Fix64 normalImpulse = -(Fix64.One + restitution) * normalSpeed / invMassSum;

            a.Velocity -= normal * (normalImpulse * a.InvMass);
            b.Velocity += normal * (normalImpulse * b.InvMass);

            ApplyFriction(ref a, ref b, normal, relative, normalImpulse, contactA, contactB);
            Separate(ref a.Position, ref b.Position, a.InvMass, b.InvMass, normal, penetration, invMassSum);
        }

        private void ApplyFriction(
            ref SimBody a, ref SimBody b,
            FixVector3 normal, FixVector3 relative, Fix64 normalImpulse,
            FixVector3 contactA, FixVector3 contactB)
        {
            FixVector3 tangentVelocity = relative - normal * FixVector3.Dot(relative, normal);
            if (tangentVelocity.SqrMagnitude == Fix64.Zero) return;

            FixVector3 tangent = tangentVelocity.Normalized;

            // Effective mass along the tangent, including each sphere's rotational inertia.
            Fix64 angularA = a.InvInertia * a.Radius * a.Radius;
            Fix64 angularB = b.InvInertia * b.Radius * b.Radius;
            Fix64 tangentMass = a.InvMass + b.InvMass + angularA + angularB;
            if (tangentMass == Fix64.Zero) return;

            Fix64 frictionImpulse = -FixVector3.Dot(relative, tangent) / tangentMass;

            Fix64 friction = Fix64.Max(a.Friction, b.Friction);
            Fix64 limit = friction * normalImpulse;
            frictionImpulse = Fix64.Clamp(frictionImpulse, -limit, limit);

            FixVector3 impulse = tangent * frictionImpulse;

            a.Velocity -= impulse * a.InvMass;
            b.Velocity += impulse * b.InvMass;

            a.AngularVelocity -= FixVector3.Cross(contactA, impulse) * a.InvInertia;
            b.AngularVelocity += FixVector3.Cross(contactB, impulse) * b.InvInertia;
        }

        private static void Separate(
            ref FixVector3 positionA, ref FixVector3 positionB,
            Fix64 invMassA, Fix64 invMassB,
            FixVector3 normal, Fix64 penetration, Fix64 invMassSum)
        {
            Fix64 corrected = penetration - SimConfig.PenetrationSlop;
            if (corrected <= Fix64.Zero) return;

            FixVector3 correction = normal * (corrected * SimConfig.PenetrationCorrection / invMassSum);

            positionA -= correction * invMassA;
            positionB += correction * invMassB;
        }

        private void ApplyStaticContact(ref SimBody body, FixVector3 normal, Fix64 penetration)
        {
            // A thrown blade lodges into scenery instead of bouncing off it - same idea as sticking into a
            // player, but the world is static so it just freezes where it hit. First static contact only
            // (Sticky, not already stuck to a body or the world).
            if (body.Sticky && body.AttachedTo < 0 && !body.StuckToWorld)
            {
                EmbedInWorld(ref body, normal, penetration);
                return;
            }

            FixVector3 contact = -normal * body.Radius;
            FixVector3 contactVelocity = body.Velocity + FixVector3.Cross(body.AngularVelocity, contact);

            Fix64 normalSpeed = FixVector3.Dot(contactVelocity, normal);

            if (normalSpeed < Fix64.Zero)
            {
                Fix64 restitution = body.Restitution;
                if (Fix64.Abs(normalSpeed) < SimConfig.RestitutionThreshold) restitution = Fix64.Zero;

                Fix64 normalImpulse = -(Fix64.One + restitution) * normalSpeed / body.InvMass;
                body.Velocity += normal * (normalImpulse * body.InvMass);

                ApplyStaticFriction(ref body, normal, contact, normalImpulse);
            }

            Fix64 corrected = penetration - SimConfig.PenetrationSlop;
            if (corrected > Fix64.Zero)
                body.Position += normal * (corrected * SimConfig.PenetrationCorrection);
        }

        private void ApplyStaticFriction(ref SimBody body, FixVector3 normal, FixVector3 contact, Fix64 normalImpulse)
        {
            FixVector3 contactVelocity = body.Velocity + FixVector3.Cross(body.AngularVelocity, contact);
            FixVector3 tangentVelocity = contactVelocity - normal * FixVector3.Dot(contactVelocity, normal);

            if (tangentVelocity.SqrMagnitude == Fix64.Zero) return;

            FixVector3 tangent = tangentVelocity.Normalized;

            Fix64 angular = body.InvInertia * body.Radius * body.Radius;
            Fix64 tangentMass = body.InvMass + angular;
            if (tangentMass == Fix64.Zero) return;

            Fix64 frictionImpulse = -FixVector3.Dot(contactVelocity, tangent) / tangentMass;

            Fix64 limit = body.Friction * normalImpulse;
            frictionImpulse = Fix64.Clamp(frictionImpulse, -limit, limit);

            FixVector3 impulse = tangent * frictionImpulse;

            body.Velocity += impulse * body.InvMass;
            body.AngularVelocity += FixVector3.Cross(contact, impulse) * body.InvInertia;
        }

        /// <summary>
        /// Rescues a body that has fallen out of the world (through the floor, off an edge) before it runs
        /// away to a coordinate that overflows fixed point. A player is dropped back in from above so it
        /// lands on the arena; anything else (a stray projectile) is simply removed. Deterministic - every
        /// peer catches the same body on the same tick - so it never causes a desync.
        /// </summary>
        private void CatchFallenBodies()
        {
            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active || body.InvMass == Fix64.Zero || body.Position.Y >= SimConfig.KillFloorY)
                    continue;

                if (body.Kind == BodyKind.Player)
                {
                    body.Position = new FixVector3(body.Position.X, SimConfig.FallRecoveryHeight, body.Position.Z);
                    body.Velocity = FixVector3.Zero;
                    body.AngularVelocity = FixVector3.Zero;
                }
                else
                {
                    body.Active = false;
                }
            }
        }

        private bool IsTrigger(in SimBody body) =>
            body.Kind == BodyKind.Projectile && Projectiles.Get(body.ProjectileKind).IsTrigger;

        /// <summary>
        /// A trigger spell touching a player: damage once per spell per player, like the live
        /// DealDamageWhenTriggerEnter (OnTriggerEnter fires once while the ball stays inside). Spells never
        /// hurt enemies (the live canDamageOrigin / ignoreOrigin) nor interact with other projectiles.
        /// </summary>
        private void ResolveTrigger(int ia, int ib)
        {
            bool aTrigger = IsTrigger(Bodies[ia]);
            if (aTrigger && IsTrigger(Bodies[ib])) return;

            int spell = aTrigger ? ia : ib;
            int victim = aTrigger ? ib : ia;
            if (Bodies[victim].Kind != BodyKind.Player) return;

            ref SimBody s = ref Bodies[spell];
            Fix64 reach = s.Radius + Bodies[victim].Radius;
            if ((Bodies[victim].Position - s.Position).SqrMagnitude >= reach * reach) return;

            ulong bit = 1UL << (victim & 63);
            if ((s.AttackHitMask & bit) != 0) return;
            s.AttackHitMask |= bit;

            ProjectileConfig config = Projectiles.Get(s.ProjectileKind);
            DealDamage(victim, config.Damage);
            if (config.DestroyOnHit) s.Active = false;
        }

        private bool TouchesScenery(in SimBody body)
        {
            if (Mesh == null)
                return body.Position.Y - body.Radius <= SimConfig.GroundY ||
                       body.Position.Flat.Magnitude + body.Radius >= SimConfig.ArenaRadius;

            int count = Mesh.GatherCandidates(body.Position, body.Radius, meshCandidates);
            for (int k = 0; k < count; k++)
                if (Mesh.SphereContact(meshCandidates[k], body.Position, body.Radius, out _, out _)) return true;
            return false;
        }

        /// <summary>The flame wave widens as it travels (the live GrowSizeOvertime).</summary>
        private void GrowProjectiles()
        {
            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active || body.Kind != BodyKind.Projectile || body.AttachedTo >= 0) continue;

                Fix64 growth = Projectiles.Get(body.ProjectileKind).RadiusGrowthPerTick;
                if (growth > Fix64.Zero) body.Radius += growth;
            }
        }

        /// <summary>
        /// The boss calls its thrown sword back (the live DestroyTrackedProjectile): every sticky projectile
        /// it threw vanishes, in flight, lodged in a player, or stuck in the floor.
        /// </summary>
        private void RecallThrownWeapons(int ownerIndex)
        {
            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active || body.Kind != BodyKind.Projectile || !body.Sticky || body.Owner != ownerIndex) continue;
                Detach(ref body);
            }
        }

        /// <summary>
        /// A player hurt an enemy: book it in the player's threat (the live BaseAI.RegisterDamage), which the
        /// boss reads when it re-picks its target.
        /// </summary>
        private void RegisterThreat(int playerIndex, Fix64 damage)
        {
            ref SimBody player = ref Bodies[playerIndex];
            if (player.Kind != BodyKind.Player || damage <= Fix64.Zero) return;

            player.ThreatTotal += damage;
            player.ThreatRecent += damage;
            player.LastThreatTick = Tick;
        }

        /// <summary>Recent threat fades at the live ThreatDecayRate (0.2 a second).</summary>
        private void DecayThreat()
        {
            Fix64 decay = SimConfig.ThreatDecayPerSecond * SimConfig.DeltaTime;
            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active || body.Kind != BodyKind.Player || body.ThreatRecent == Fix64.Zero) continue;
                body.ThreatRecent = Fix64.Max(Fix64.Zero, body.ThreatRecent - decay);
            }
        }

        private void ExpireBodies()
        {
            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active || body.Lifetime < 0) continue;

                body.Lifetime--;
                if (body.Lifetime <= 0) body.Active = false;
            }
        }

        /// <summary>Deterministic PRNG (xorshift32). Part of the state, so rollback restores it too.</summary>
        private uint NextRandom()
        {
            randomState ^= randomState << 13;
            randomState ^= randomState >> 17;
            randomState ^= randomState << 5;
            return randomState;
        }

        /// <summary>Has the enemy wander stream not been seeded yet? (Zero is the unseeded sentinel.)</summary>
        public bool EnemyRandomUnseeded => enemyRandomState == 0;

        /// <summary>Seeds the enemy wander stream. Called once, lazily, by the wander on its first draw.</summary>
        public void SeedEnemyRandom(uint seed) => enemyRandomState = seed == 0 ? 1u : seed;

        /// <summary>
        /// Advances the enemy wander stream (xorshift32) and returns it. Only called after seeding, so it
        /// never runs on the zero state (where xorshift would stick at zero). Part of the state, so
        /// rollback restores it too.
        /// </summary>
        public uint NextEnemyRandom()
        {
            enemyRandomState ^= enemyRandomState << 13;
            enemyRandomState ^= enemyRandomState >> 17;
            enemyRandomState ^= enemyRandomState << 5;
            return enemyRandomState;
        }

        // Everything below is simulation state. Anything left out of here diverges on rollback,
        // silently and only under latency - which is the worst possible way to find a bug.
        public uint ExportRandomState() => randomState;

        public void ImportRandomState(uint state) => randomState = state == 0 ? 1u : state;

        public uint ExportEnemyRandomState() => enemyRandomState;

        /// <summary>Zero is a legitimate "unseeded" value here, so - unlike <see cref="ImportRandomState"/> -
        /// it must NOT be coerced to one, or a pre-roam snapshot would restore as spuriously seeded.</summary>
        public void ImportEnemyRandomState(uint state) => enemyRandomState = state;

        public void CopyCooldownsTo(int[] target) => Array.Copy(fireCooldown, target, fireCooldown.Length);

        public void CopyCooldownsFrom(int[] source) => Array.Copy(source, fireCooldown, fireCooldown.Length);

        public int CooldownCount => fireCooldown.Length;

        public void CopyTo(SimWorld target)
        {
            Array.Copy(Bodies, target.Bodies, Bodies.Length);
            Array.Copy(fireCooldown, target.fireCooldown, fireCooldown.Length);
            target.Tick = Tick;
            target.randomState = randomState;
            target.enemyRandomState = enemyRandomState;
        }

        public SimWorld Clone()
        {
            // Carry EVERY library, or the clone quietly diverges: no attacks means no hitboxes, no mesh
            // means it falls through the level, no projectile configs means its swords are the wrong size.
            var clone = new SimWorld(randomState, Attacks, Hurtboxes, Mesh, Projectiles);
            CopyTo(clone);
            return clone;
        }

        /// <summary>
        /// Fingerprint of the entire simulation state. Equal checksums on two machines means
        /// they agree bit for bit; this is the invariant the harness asserts every tick.
        /// </summary>
        public ulong Checksum()
        {
            ulong hash = 1469598103934665603UL;

            Mix(ref hash, (ulong)Tick);
            Mix(ref hash, randomState);
            Mix(ref hash, enemyRandomState);

            for (int i = 0; i < Bodies.Length; i++)
            {
                ref SimBody body = ref Bodies[i];
                if (!body.Active)
                {
                    Mix(ref hash, 0UL);
                    continue;
                }

                Mix(ref hash, (ulong)(byte)body.Kind);
                Mix(ref hash, (ulong)body.Position.X.Raw);
                Mix(ref hash, (ulong)body.Position.Y.Raw);
                Mix(ref hash, (ulong)body.Position.Z.Raw);
                Mix(ref hash, (ulong)body.Velocity.X.Raw);
                Mix(ref hash, (ulong)body.Velocity.Y.Raw);
                Mix(ref hash, (ulong)body.Velocity.Z.Raw);
                Mix(ref hash, (ulong)body.AngularVelocity.X.Raw);
                Mix(ref hash, (ulong)body.AngularVelocity.Y.Raw);
                Mix(ref hash, (ulong)body.AngularVelocity.Z.Raw);
                Mix(ref hash, (ulong)body.Lifetime);

                // Attachment is state. Left out of the checksum, a desynced stick would go unnoticed.
                Mix(ref hash, (ulong)body.AttachedTo);
                Mix(ref hash, body.StuckToWorld ? 1UL : 0UL);
                Mix(ref hash, (ulong)body.AttachTicksLeft);
                Mix(ref hash, (ulong)body.AttachOffset.X.Raw);
                Mix(ref hash, (ulong)body.AttachOffset.Y.Raw);
                Mix(ref hash, (ulong)body.AttachOffset.Z.Raw);
                Mix(ref hash, (ulong)body.BladeDirection.X.Raw);
                Mix(ref hash, (ulong)body.BladeDirection.Y.Raw);
                Mix(ref hash, (ulong)body.BladeDirection.Z.Raw);

                // Facing places every baked hitbox, and the attack cursor decides which frame is live.
                Mix(ref hash, (ulong)body.Facing.X.Raw);
                Mix(ref hash, (ulong)body.Facing.Z.Raw);
                Mix(ref hash, (ulong)body.AttackId);
                Mix(ref hash, (ulong)body.AttackStartTick);
                Mix(ref hash, body.AttackHitMask);

                // Enemy steering. Position would catch a desync one tick later, but flagging it here
                // pins the divergence to the tick the brains disagreed.
                Mix(ref hash, body.HasMoveTarget ? 1UL : 0UL);
                Mix(ref hash, (ulong)body.MoveTarget.X.Raw);
                Mix(ref hash, (ulong)body.MoveTarget.Z.Raw);
                Mix(ref hash, (ulong)body.MoveSpeed.Raw);

                // Enemy AI decision state. It now lives on the body, so it must be in the fingerprint too:
                // a client that resimulates the brain and lands on a different decision (a different state,
                // a cooldown one tick off) has desynced, and this is what makes that fail loudly.
                Mix(ref hash, (ulong)(byte)body.AiState);
                Mix(ref hash, (ulong)body.AttackCooldown);
                Mix(ref hash, body.WasAttacking ? 1UL : 0UL);
                Mix(ref hash, (ulong)body.PoiseDamage.Raw);
                Mix(ref hash, (ulong)body.StaggerTimer);

                // Health decides who is alive; a desynced death would otherwise show up only later,
                // as one peer fighting an enemy the other has already buried.
                Mix(ref hash, (ulong)body.Health.Raw);
                Mix(ref hash, (ulong)body.HurtboxId);
                Mix(ref hash, (ulong)body.GaitPhase.Raw);
                Mix(ref hash, (ulong)body.DashStamina.Raw);
                Mix(ref hash, body.Unarmed ? 1UL : 0UL);
                Mix(ref hash, (ulong)(long)body.TargetIndex);
                Mix(ref hash, (ulong)(long)body.RetargetTimer);
                Mix(ref hash, (ulong)body.ThreatTotal.Raw);
                Mix(ref hash, (ulong)body.ThreatRecent.Raw);
                Mix(ref hash, (ulong)(long)body.LastThreatTick);
            }

            return hash;
        }

        private static void Mix(ref ulong hash, ulong value)
        {
            hash ^= value;
            hash *= 1099511628211UL;
        }
    }
}
