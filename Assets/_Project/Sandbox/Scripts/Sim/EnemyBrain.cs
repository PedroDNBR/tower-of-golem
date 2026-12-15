namespace TW.Sandbox.Sim
{
    public enum EnemyState : byte
    {
        Roaming = 0,
        Chasing = 1,
        Attacking = 2,
        BackingOff = 3,
        Circling = 4,
        Fleeing = 5,
        Staggered = 6,
    }

    /// <summary>
    /// Which family an enemy behaves like. Replaces the old class-per-enemy inheritance (Melee, Ranged,
    /// Dog, Citizen) with data, so one brain covers them all.
    /// </summary>
    public enum EnemyArchetypeKind : byte
    {
        Melee = 0,
        Ranged = 1,
        Dog = 2,
        Citizen = 3,
        FireGuardian = 4,
    }

    /// <summary>
    /// One attack in an enemy's moveset: which baked attack, the distance band it is used at, and the
    /// recovery after it. Style (melee/ranged) is only a PREFERENCE now - an enemy picks whatever attack
    /// fits the current distance, so a ranged enemy uses its short-range attack to defend when cornered,
    /// and a melee enemy uses a ranged poke when the target is out of reach. The band is what makes that
    /// automatic. Order matters when bands overlap: the first match wins, so put the signature attack first.
    /// </summary>
    public struct AttackOption
    {
        public int AttackId;
        public Fix64 MinRange;
        public Fix64 MaxRange;
        public int CooldownTicks;

        /// <summary>
        /// Weight in the live weighted-random pick (ActionSnapshot.score). Only read when the archetype's
        /// WeightedMoveset is on; 0 never picks it.
        /// </summary>
        public int Score;

        /// <summary>
        /// Facing window, as cosines of the live ActionSnapshot min/max angle (precomputed once, no trig per
        /// tick): the target qualifies when cos(angle to target) lies in [MaxAngleCos, MinAngleCos]. Unused
        /// unless HasAngleWindow.
        /// </summary>
        public bool HasAngleWindow;
        public Fix64 MaxAngleCos;
        public Fix64 MinAngleCos;
    }

    /// <summary>Tuning for one enemy family. What used to be a subclass is now a row of numbers.</summary>
    public struct EnemyArchetype
    {
        public EnemyArchetypeKind Kind;

        public Fix64 MoveSpeed;
        public Fix64 SightRange;

        /// <summary>
        /// The distance this enemy WANTS to keep from its target - its style. It repositions toward this
        /// whenever it is not attacking: a melee enemy sits close, a ranged one hangs back and retreats to
        /// it after being forced to defend up close. Not a hard rule, just the preference the moveset bands
        /// override when the situation demands.
        ///
        /// Keep it comfortably INSIDE the enemy's preferred attack band (by more than
        /// SimConfig.EnemyRepositionTolerance): if the "hold at preferred range" zone reached past the band,
        /// an approaching enemy would stop just short and never enter the band to attack.
        /// </summary>
        public Fix64 PreferredRange;

        /// <summary>The attacks this enemy can choose from, by distance. Empty = never attacks.</summary>
        public AttackOption[] Moveset;

        /// <summary>
        /// Pick like the live BaseAI.GetAction: a weighted-random draw by Score over every option whose
        /// distance AND facing window fit. Off = the old first-match-by-range pick.
        /// </summary>
        public bool WeightedMoveset;

        /// <summary>
        /// Keep a target once acquired, however far it goes (the live currentPlayerInsight), instead of
        /// re-taking the nearest player in sight every tick. With ThreatRetarget it is re-picked every 3 s by
        /// threat, like the live Boss.
        /// </summary>
        public bool KeepsTarget;
        public bool ThreatRetarget;

        /// <summary>Attack played while Unarmed (the live UnarmedState's RecoverWeapon), or -1.</summary>
        public int RecoverWeaponAttackId;

        public static EnemyArchetype Melee => new EnemyArchetype
        {
            Kind = EnemyArchetypeKind.Melee,
            MoveSpeed = Fix64.FromFloat(3.5f),
            SightRange = Fix64.FromFloat(12f),
            PreferredRange = Fix64.FromFloat(1.6f), // inside the [0, 2.2] band with tolerance to spare
            RecoverWeaponAttackId = -1,
            Moveset = new[]
            {
                new AttackOption { AttackId = 0, MinRange = Fix64.Zero, MaxRange = Fix64.FromFloat(2.2f),
                    CooldownTicks = SimConfig.TicksPerSecond * 2 },
            },
        };

        public static EnemyArchetype Dog => new EnemyArchetype
        {
            Kind = EnemyArchetypeKind.Dog,
            MoveSpeed = Fix64.FromFloat(6.5f),
            SightRange = Fix64.FromFloat(14f),
            PreferredRange = Fix64.FromFloat(1.2f), // inside the [0, 1.8] band with tolerance to spare
            RecoverWeaponAttackId = -1,
            Moveset = new[]
            {
                new AttackOption { AttackId = 0, MinRange = Fix64.Zero, MaxRange = Fix64.FromFloat(1.8f),
                    CooldownTicks = SimConfig.TicksPerSecond },
            },
        };

        public static EnemyArchetype Ranged => new EnemyArchetype
        {
            Kind = EnemyArchetypeKind.Ranged,
            MoveSpeed = Fix64.FromFloat(3f),
            SightRange = Fix64.FromFloat(16f),
            PreferredRange = Fix64.FromInt(8), // keeps its distance
            RecoverWeaponAttackId = -1,
            Moveset = new[]
            {
                new AttackOption { AttackId = 0, MinRange = Fix64.FromInt(5), MaxRange = Fix64.FromInt(12),
                    CooldownTicks = SimConfig.TicksPerSecond * 2 },
            },
        };

        public static EnemyArchetype Citizen => new EnemyArchetype
        {
            Kind = EnemyArchetypeKind.Citizen,
            MoveSpeed = Fix64.FromFloat(4f),
            SightRange = Fix64.FromFloat(8f),
            PreferredRange = Fix64.Zero,
            RecoverWeaponAttackId = -1,
            Moveset = System.Array.Empty<AttackOption>(), // never attacks
        };

        /// <summary>
        /// The FireGuardian boss: a two-attack moveset. It likes to keep sword-throwing distance and hurl
        /// its blade (attack 1) from afar; if a player closes in it slashes (attack 0) to defend, then
        /// backs off to throw again. The attack ids match the ClaudeBossArenaTest attack tables:
        /// 0 = GuardianUpToDownSlash, 1 = GuardianThrowSword.
        /// </summary>
        public static EnemyArchetype FireGuardian => new EnemyArchetype
        {
            Kind = EnemyArchetypeKind.FireGuardian,
            MoveSpeed = Fix64.FromFloat(3f),
            SightRange = Fix64.FromFloat(18f),
            PreferredRange = Fix64.FromInt(7),
            RecoverWeaponAttackId = -1,
            Moveset = new[]
            {
                new AttackOption { AttackId = 1, MinRange = Fix64.FromInt(4), MaxRange = Fix64.FromInt(14),
                    CooldownTicks = SimConfig.TicksPerSecond * 3 },
                new AttackOption { AttackId = 0, MinRange = Fix64.Zero, MaxRange = Fix64.FromFloat(2.5f),
                    CooldownTicks = SimConfig.TicksPerSecond * 3 / 2 },
            },
        };
    }

    /// <summary>
    /// Server-only decision maker for one enemy. It reads the sim (which is deterministic) and emits an
    /// <see cref="EnemyIntent"/>. The brain itself does NOT need to be deterministic - only its output,
    /// which is replicated - but it is written in pure fixed point anyway so it can be tested headless.
    ///
    /// This is the "decide" half of decide/execute. The "execute" half lives in SimWorld and IS
    /// deterministic, so clients holding the same intent steer the enemy identically.
    /// </summary>
    public sealed class EnemyBrain
    {
        public readonly int BodyIndex;
        public EnemyArchetype Archetype;

        // No per-instance state lives here any more: State, the attack cooldown, the "was attacking" edge,
        // and the circle assignment all live on the SimBody (see SimBody.AiState / AttackCooldown /
        // WasAttacking / ForcedToCircle / CircleOffset). The brain is now a pure function of world state +
        // archetype, so the server and any client re-running it from the same world land on the same
        // decision - the prerequisite for input-only networking.

        public EnemyBrain(int bodyIndex, in EnemyArchetype archetype)
        {
            BodyIndex = bodyIndex;
            Archetype = archetype;
            // Initial AiState (Roaming) is the SimBody default, set when the enemy body is spawned.
        }

        /// <summary>Damage from a player switches a citizen to fleeing, like the old Citizen.OnDamage.</summary>
        public void OnDamaged(SimWorld world)
        {
            if (Archetype.Kind == EnemyArchetypeKind.Citizen)
                world.Bodies[BodyIndex].AiState = EnemyState.Fleeing;
        }

        public EnemyIntent Think(SimWorld world, IWanderSource wander)
        {
            ref SimBody self = ref world.Bodies[BodyIndex];
            if (!self.Active) return EnemyIntent.None;

            // Cooldown is the gap AFTER an attack, so it only counts down BETWEEN swings, never during one
            // (or an attack longer than its cooldown would re-trigger the instant it ended - the hitbox
            // never turning off). It was set from the chosen attack when the swing began and left untouched
            // through the swing, so the recovery is that attack's own gap, measured from its end.
            bool attackingNow = self.AttackId >= 0;
            if (!attackingNow && self.AttackCooldown > 0) self.AttackCooldown--;
            self.WasAttacking = attackingNow;

            // Stunned by a stagger: do nothing until it wears off (SimWorld.Step counts the timer down).
            // The cooldown above still recovers meanwhile, so it can act the moment the stun ends.
            if (self.StaggerTimer > 0)
            {
                self.AiState = EnemyState.Staggered;
                return EnemyIntent.None;
            }

            int target = Archetype.KeepsTarget ? ResolveKeptTarget(world, ref self) : FindTarget(world, self.Position);

            return Archetype.Kind == EnemyArchetypeKind.Citizen
                ? ThinkCitizen(world, ref self, target, wander)
                : ThinkAggressor(world, ref self, target, wander);
        }

        private EnemyIntent ThinkAggressor(SimWorld world, ref SimBody self, int target, IWanderSource wander)
        {
            if (target < 0)
            {
                self.AiState = EnemyState.Roaming;
                return Roam(world, ref self, wander);
            }

            FixVector3 targetPos = world.Bodies[target].Position;
            Fix64 distance = (targetPos - self.Position).Flat.Magnitude;

            // Already committed to a swing: hold position and keep facing the target until it resolves.
            if (self.AttackId >= 0)
            {
                self.AiState = EnemyState.Attacking;
                return FaceOnly(targetPos);
            }

            if (self.ForcedToCircle)
            {
                self.AiState = EnemyState.Circling;
                return MoveTo(targetPos + self.CircleOffset, targetPos);
            }

            // Pick whatever attack fits the current distance (first match in the moveset). This is what
            // makes style a preference: a cornered ranged enemy finds its short-range attack valid and
            // defends with it; a melee enemy at a distance finds only its poke valid, if it has one.
            // Weaponless (the sword was thrown and the swing that brings it back never finished): fetch a
            // new one before anything else, like the live UnarmedState. Live gates this on actionFlag, which
            // only FollowPlayerState clears - so a boss staggered mid-throw stayed unarmed forever. Here the
            // recovery gap still counts down while unarmed, so it always comes back.
            if (self.Unarmed && Archetype.RecoverWeaponAttackId >= 0)
            {
                if (self.AttackCooldown > 0) return FaceOnly(targetPos);
                self.AiState = EnemyState.Attacking;
                return Attack(Archetype.RecoverWeaponAttackId, targetPos);
            }

            if (self.AttackCooldown == 0)
            {
                int option = Archetype.WeightedMoveset
                    ? SelectWeighted(world, self, targetPos, distance)
                    : SelectAttack(distance);
                if (option >= 0)
                {
                    self.AiState = EnemyState.Attacking;
                    self.AttackCooldown = Archetype.Moveset[option].CooldownTicks;
                    return Attack(Archetype.Moveset[option].AttackId, targetPos);
                }
            }

            // Nothing to throw right now: settle at the range it prefers. Approach if too far, retreat if
            // too close (the ranged enemy peeling away after being forced to defend), and once there just
            // hold and face - no creeping, which kept restarting the walk stride between swings.
            Fix64 gap = distance - Archetype.PreferredRange;
            if (Fix64.Abs(gap) <= SimConfig.EnemyRepositionTolerance)
            {
                self.AiState = EnemyState.Chasing;
                return FaceOnly(targetPos);
            }

            self.AiState = gap < Fix64.Zero ? EnemyState.BackingOff : EnemyState.Chasing;
            return MoveTo(ApproachPoint(self.Position, targetPos, Archetype.PreferredRange), targetPos);
        }

        /// <summary>
        /// The first attack in the moveset whose band contains this distance and that is off cooldown-free
        /// (the caller checks the shared cooldown). Order is priority: signature attack first. -1 if none
        /// fits, which sends the enemy to reposition instead.
        /// </summary>
        private int SelectAttack(Fix64 distance)
        {
            AttackOption[] moveset = Archetype.Moveset;
            if (moveset == null) return -1;

            for (int i = 0; i < moveset.Length; i++)
            {
                AttackOption option = moveset[i];
                if (option.AttackId >= 0 && distance >= option.MinRange && distance <= option.MaxRange)
                    return i;
            }

            return -1;
        }

        /// <summary>
        /// The live BaseAI.GetAction: total the scores of the options whose distance and facing windows fit,
        /// roll an integer in [0, total] - inclusive, so a roll of exactly total picks nothing this tick, as
        /// live - and walk the options until the running score passes the roll. The roll comes from the
        /// world's enemy stream, so every peer replaying this tick draws the same action.
        /// </summary>
        private int SelectWeighted(SimWorld world, in SimBody self, FixVector3 targetPos, Fix64 distance)
        {
            AttackOption[] moveset = Archetype.Moveset;
            if (moveset == null || moveset.Length == 0) return -1;

            FixVector3 toTarget = (targetPos - self.Position).Flat;
            FixVector3 facing = self.Facing.Flat;
            Fix64 cos = toTarget.SqrMagnitude == Fix64.Zero || facing.SqrMagnitude == Fix64.Zero
                ? Fix64.One
                : FixVector3.Dot(facing.Normalized, toTarget.Normalized);

            int total = 0;
            for (int i = 0; i < moveset.Length; i++)
                if (Fits(moveset[i], distance, cos)) total += moveset[i].Score;
            if (total <= 0) return -1;

            if (world.EnemyRandomUnseeded) world.SeedEnemyRandom(SimConfig.EnemyBrainSeed);
            int roll = (int)(world.NextEnemyRandom() % (uint)(total + 1));

            int accumulated = 0;
            for (int i = 0; i < moveset.Length; i++)
            {
                if (moveset[i].Score <= 0 || !Fits(moveset[i], distance, cos)) continue;
                accumulated += moveset[i].Score;
                if (accumulated > roll) return i;
            }
            return -1;
        }

        private static bool Fits(in AttackOption option, Fix64 distance, Fix64 cos)
        {
            if (option.AttackId < 0 || distance < option.MinRange || distance > option.MaxRange) return false;
            if (!option.HasAngleWindow) return true;
            return cos >= option.MaxAngleCos && cos <= option.MinAngleCos;
        }

        /// <summary>
        /// The live target rules: keep the current target while it lives; with none, take the nearest player
        /// in sight; and every 3 s re-pick by threat among the players that have hurt it (none have = keep).
        /// </summary>
        private int ResolveKeptTarget(SimWorld world, ref SimBody self)
        {
            if (self.TargetIndex >= 0 && !IsLivePlayer(world, self.TargetIndex)) self.TargetIndex = -1;
            if (self.TargetIndex < 0) self.TargetIndex = FindTarget(world, self.Position);

            if (Archetype.ThreatRetarget)
            {
                if (self.RetargetTimer > 0)
                {
                    self.RetargetTimer--;
                }
                else
                {
                    self.RetargetTimer = SimConfig.RetargetIntervalTicks;
                    int best = BestThreat(world, self.Position);
                    if (best >= 0) self.TargetIndex = best;
                }
            }

            return self.TargetIndex;
        }

        private static bool IsLivePlayer(SimWorld world, int index) =>
            index < world.Bodies.Length && world.Bodies[index].Active && world.Bodies[index].Kind == BodyKind.Player;

        /// <summary>The live BaseAI.GetBestTarget, over the threat each player carries.</summary>
        private static int BestThreat(SimWorld world, FixVector3 from)
        {
            int best = -1;
            Fix64 bestScore = Fix64.Zero;

            for (int i = 0; i < world.Bodies.Length; i++)
            {
                ref SimBody p = ref world.Bodies[i];
                if (!p.Active || p.Kind != BodyKind.Player || p.ThreatTotal <= Fix64.Zero) continue;

                Fix64 score = p.ThreatTotal * SimConfig.ThreatTotalWeight;
                if (world.Tick - p.LastThreatTick <= SimConfig.ThreatRecentWindowTicks)
                    score += p.ThreatRecent * SimConfig.ThreatRecentWeight;

                Fix64 distance = (p.Position - from).Flat.Magnitude;
                score += Fix64.Clamp(SimConfig.ThreatProximityRange - distance, Fix64.Zero, SimConfig.ThreatProximityRange);

                if (world.EnemyRandomUnseeded) world.SeedEnemyRandom(SimConfig.EnemyBrainSeed);
                score += Fix64.FromInt((int)(world.NextEnemyRandom() % 1024u)) / Fix64.FromInt(1024) * SimConfig.ThreatJitter;

                if (best >= 0 && score <= bestScore) continue;
                bestScore = score;
                best = i;
            }

            return best;
        }

        private EnemyIntent ThinkCitizen(SimWorld world, ref SimBody self, int threat, IWanderSource wander)
        {
            if (self.AiState == EnemyState.Fleeing && threat >= 0)
            {
                FixVector3 threatPos = world.Bodies[threat].Position;
                FixVector3 away = (self.Position - threatPos).Flat;
                FixVector3 dir = away.SqrMagnitude == Fix64.Zero ? self.Facing : away.Normalized;

                FixVector3 flee = self.Position + dir * Fix64.FromInt(6);
                return MoveTo(flee, self.Position + dir);
            }

            self.AiState = EnemyState.Roaming;
            return Roam(world, ref self, wander);
        }

        private EnemyIntent Roam(SimWorld world, ref SimBody self, IWanderSource wander)
        {
            // Re-issue the current target rather than returning None: an intent with HasMoveTarget=false
            // CLEARS the target, so "no new orders" would cancel the walk every other tick and the
            // enemy would jitter on the spot instead of roaming.
            if (self.HasMoveTarget) return MoveTo(self.MoveTarget, self.MoveTarget);

            FixVector3 spot = wander.NextWanderPoint(world, self.Position);
            return MoveTo(spot, spot);
        }

        private EnemyIntent MoveTo(FixVector3 point, FixVector3 face) => new EnemyIntent
        {
            HasMoveTarget = true,
            MoveTarget = point,
            MoveSpeed = Archetype.MoveSpeed,
            HasFaceTarget = true,
            FaceTarget = face,
            StartAttackId = -1,
        };

        private static EnemyIntent FaceOnly(FixVector3 face) => new EnemyIntent
        {
            HasMoveTarget = false,
            HasFaceTarget = true,
            FaceTarget = face,
            StartAttackId = -1,
        };

        private EnemyIntent Attack(int attackId, FixVector3 targetPos)
        {
            EnemyIntent intent = FaceOnly(targetPos);
            intent.StartAttackId = attackId;
            return intent;
        }

        /// <summary>A point <paramref name="desired"/> metres from the target, on the line toward self.</summary>
        private static FixVector3 ApproachPoint(FixVector3 selfPos, FixVector3 targetPos, Fix64 desired)
        {
            FixVector3 toSelf = (selfPos - targetPos).Flat;
            if (toSelf.SqrMagnitude == Fix64.Zero) return targetPos;

            return targetPos + toSelf.Normalized * desired;
        }

        private int FindTarget(SimWorld world, FixVector3 from)
        {
            int best = -1;
            Fix64 bestSqr = Archetype.SightRange * Archetype.SightRange;

            for (int i = 0; i < world.Bodies.Length; i++)
            {
                ref SimBody body = ref world.Bodies[i];
                if (!body.Active || body.Kind != BodyKind.Player) continue;

                Fix64 sqr = (body.Position - from).Flat.SqrMagnitude;
                if (sqr >= bestSqr) continue;

                bestSqr = sqr;
                best = i;
            }

            return best;
        }
    }

    /// <summary>
    /// Source of wander points. Draws its randomness from the WORLD's enemy RNG stream, not from private
    /// state, so a rollback restores it with the rest of the world and a client re-running the brain draws
    /// the same points the server did.
    /// </summary>
    public interface IWanderSource
    {
        FixVector3 NextWanderPoint(SimWorld world, FixVector3 around);
    }

    /// <summary>
    /// Seeded wander inside the arena; used by tests and fine as a default. It holds only its seed and
    /// radius (immutable config): the mutable RNG state lives in <see cref="SimWorld"/>, seeded lazily on
    /// the first draw. "Lazily" is safe for rollback because once the world stream is seeded (non-zero) a
    /// restore never re-seeds it - it just carries whatever value the snapshot held.
    /// </summary>
    public sealed class SeededWander : IWanderSource
    {
        private readonly uint seed;
        private readonly Fix64 radius;

        public SeededWander(uint seed, Fix64 radius)
        {
            this.seed = seed == 0 ? 1u : seed;
            this.radius = radius;
        }

        public FixVector3 NextWanderPoint(SimWorld world, FixVector3 around)
        {
            if (world.EnemyRandomUnseeded) world.SeedEnemyRandom(seed);

            Fix64 x = NextUnit(world) * radius;
            Fix64 z = NextUnit(world) * radius;
            return new FixVector3(around.X + x, around.Y, around.Z + z);
        }

        /// <summary>Value in [-1, 1] from a fixed 1/1024 grid, so it stays exact.</summary>
        private static Fix64 NextUnit(SimWorld world)
        {
            int v = (int)(world.NextEnemyRandom() % 2049u) - 1024;
            return Fix64.FromInt(v) / Fix64.FromInt(1024);
        }
    }

    /// <summary>Deterministic angle helpers for config conversion (never per tick): pure Fix64, no float trig.</summary>
    public static class FixAngles
    {
        private static readonly Fix64 DegToRad = Fix64.FromDouble(System.Math.PI / 180.0);

        /// <summary>
        /// cos(degrees) by a Taylor series in Fix64 after folding into [0, 90]. Integer arithmetic only, so
        /// every peer gets the same bits from the same authored angle. Error well under 1e-4.
        /// </summary>
        public static Fix64 CosDegrees(Fix64 degrees)
        {
            Fix64 d = Fix64.Abs(degrees);
            Fix64 full = Fix64.FromInt(360);
            while (d >= full) d -= full;
            if (d > Fix64.FromInt(180)) d = full - d;

            // Fold onto [0, 90] (cos(180 - x) = -cos x) so the series stays short and accurate.
            bool negate = d > Fix64.FromInt(90);
            if (negate) d = Fix64.FromInt(180) - d;

            Fix64 x = d * DegToRad;
            Fix64 x2 = x * x;
            Fix64 term = Fix64.One;
            Fix64 sum = Fix64.One;
            for (int n = 1; n <= 7; n++)
            {
                term = -term * x2 / Fix64.FromInt((2 * n - 1) * (2 * n));
                sum += term;
            }
            return negate ? -sum : sum;
        }
    }
}
