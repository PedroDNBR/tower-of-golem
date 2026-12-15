using System;
using System.Collections.Generic;

namespace TW.Sandbox.Sim
{
    /// <summary>
    /// Tests for the FireGuardian migration: the live boss's weighted moveset, its target rules, the
    /// unarmed phase, its trigger spells and the per-collider damage of its baked swings.
    /// </summary>
    public static partial class SimTestSuite
    {
        private static IEnumerable<SimTestResult> FireGuardianParityTests()
        {
            yield return CosDegreesIsAccurate();
            yield return WeightedPickFollowsScoresAndWindows();
            yield return ThreatRetargetsToTheAttacker();
            yield return UnarmedBossFetchesItsWeapon();
            yield return RecallRemovesTheThrownSword();
            yield return TriggerSpellHurtsWithoutPushing();
            yield return FlameWaveGrowsAndHitsOnce();
            yield return HitWindowReopensAndUsesBakedDamage();
            yield return AttackEndsAtTheLiveExitFrame();
            yield return FixedTrigIsAccurate();
            yield return BossTurnsLikeTheLiveSlerp();
        }

        private static SimTestResult FixedTrigIsAccurate()
        {
            double worst = 0;
            for (int i = -20; i <= 20; i++)
            {
                double radians = i * 0.37;
                FixAngles.SinCos(Fix64.FromDouble(radians), out Fix64 sin, out Fix64 cos);
                worst = Math.Max(worst, Math.Max(Math.Abs(sin.ToDouble() - Math.Sin(radians)), Math.Abs(cos.ToDouble() - Math.Cos(radians))));
                double y = Math.Sin(radians) * 3, x = Math.Cos(radians) * 3;
                double atan = FixAngles.Atan2(Fix64.FromDouble(y), Fix64.FromDouble(x)).ToDouble();
                worst = Math.Max(worst, Math.Abs(atan - Math.Atan2(y, x)));
            }
            return new SimTestResult("Fixed-point sin, cos and atan2 are accurate", worst < 1e-6,
                $"worst error {worst:E2} over -7.4..7.4 rad");
        }

        /// <summary>
        /// The live boss turns by Quaternion.Slerp(rotation, target, rate): the remaining angle shrinks by
        /// (1 - rate) every step, whatever its size. From 150 deg and from dead behind (180), the sim's angle
        /// after n ticks must be 150 (or 180) * (1 - TurnRate)^n.
        /// </summary>
        private static SimTestResult BossTurnsLikeTheLiveSlerp()
        {
            double rate = SimConfig.TurnRate.ToDouble();
            var detail = new System.Text.StringBuilder();
            bool ok = true;

            foreach (double startDegrees in new[] { 150.0, 180.0 })
            {
                double start = startDegrees * Math.PI / 180.0;
                // Target along +Z; facing rotated away from it by the start angle.
                var basis = new FixBasis(new FixVector3(Fix64.FromDouble(Math.Sin(start)), Fix64.Zero, Fix64.FromDouble(Math.Cos(start))));
                var target = new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.One);

                double worst = 0;
                for (int n = 1; n <= 30; n++)
                {
                    basis = basis.TurnToward(target, SimConfig.TurnRate);
                    double angle = Math.Acos(Math.Max(-1, Math.Min(1, basis.Forward.Z.ToDouble()))) * 180.0 / Math.PI;
                    double expected = startDegrees * Math.Pow(1 - rate, n);
                    worst = Math.Max(worst, Math.Abs(angle - expected));
                }
                ok &= worst < 0.05;
                detail.Append($"from {startDegrees:F0} deg: worst {worst:F4} deg off the slerp over 30 ticks; ");
            }

            return new SimTestResult("Boss turns like the live Slerp, even from dead behind", ok, detail.ToString());
        }

        /// <summary>
        /// The live boss is free again at its attack state's exit time, 0.25 s before the clip ends: the
        /// attack (and its root motion) stops there, not at the last baked frame.
        /// </summary>
        private static SimTestResult AttackEndsAtTheLiveExitFrame()
        {
            const int frames = 60, end = 45;
            var radii = new[] { Fix64.FromFloat(0.3f) };
            var root = new FixVector3[frames];
            for (int f = 0; f < frames; f++) root[f] = new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.FromFloat(0.02f));
            var table = new AttackTable(frames, radii, new FixVector3[frames], new bool[frames], root, endFrame: end);

            var world = new SimWorld(21, new AttackLibrary(table));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));
            for (int i = 0; i < 30; i++) world.Step(new SimInput[1]);
            Fix64 startZ = world.Bodies[boss].Position.Z;
            world.StartAttack(boss, 0);

            int endedAfter = -1;
            for (int i = 1; i <= frames + 5 && endedAfter < 0; i++)
            {
                world.Step(new SimInput[1]);
                if (world.Bodies[boss].AttackId < 0) endedAfter = i;
            }
            for (int i = 0; i < 30; i++) world.Step(new SimInput[1]);
            double moved = (world.Bodies[boss].Position.Z - startZ).ToDouble();

            return new SimTestResult("Attack ends at the live exit frame, root motion with it",
                // Frame f is evaluated on step f + 1, so frames 0..end-1 run and step end + 1 clears it.
                endedAfter == end + 1 && Math.Abs(moved - end * 0.02) < 0.001,
                $"cleared on step {endedAfter} (want {end + 1}: frames 0..{end - 1} of {frames}); root motion {moved:F3} m (want {end * 0.02:F3})");
        }

        private static AttackOption Option(int id, float min, float max, int score, float minAngle = -180f, float maxAngle = 180f)
        {
            bool hasAngle = maxAngle < 180f || minAngle > 0f;
            return new AttackOption
            {
                AttackId = id,
                MinRange = Fix64.FromFloat(min),
                MaxRange = Fix64.FromFloat(max),
                Score = score,
                HasAngleWindow = hasAngle,
                MaxAngleCos = FixAngles.CosDegrees(Fix64.FromFloat(Math.Max(0f, Math.Min(180f, maxAngle)))),
                MinAngleCos = FixAngles.CosDegrees(Fix64.FromFloat(Math.Max(0f, Math.Min(180f, minAngle)))),
            };
        }

        private static EnemyArchetype WeightedArchetype(int recoverWeaponId, params AttackOption[] moves) => new EnemyArchetype
        {
            Kind = EnemyArchetypeKind.FireGuardian,
            MoveSpeed = Fix64.FromInt(2),
            SightRange = Fix64.FromInt(10),
            PreferredRange = Fix64.Zero,
            Moveset = moves,
            WeightedMoveset = true,
            KeepsTarget = true,
            ThreatRetarget = true,
            RecoverWeaponAttackId = recoverWeaponId,
        };

        /// <summary>A table with no hitboxes, just a length and the optional weapon / spawn frames.</summary>
        private static AttackTable BlankTable(int frames, int disarm = -1, int recall = -1, int rearm = -1,
            int spawnFrame = -1, ProjectileKind kind = ProjectileKind.Sword)
        {
            var radii = new[] { Fix64.FromFloat(0.3f) };
            var offsets = new FixVector3[frames];
            var live = new bool[frames];
            var root = new FixVector3[frames];

            int[] spawnFrames = null;
            ProjectileKind[] kinds = null;
            FixVector3[] spawnOffsets = null, spawnDirs = null;
            if (spawnFrame >= 0)
            {
                spawnFrames = new[] { spawnFrame };
                kinds = new[] { kind };
                spawnOffsets = new[] { new FixVector3(Fix64.Zero, Fix64.One, Fix64.One) };
                spawnDirs = new[] { new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.One) };
            }

            return new AttackTable(frames, radii, offsets, live, root, null, null, null,
                spawnFrames, kinds, spawnOffsets, spawnDirs, null, null, disarm, recall, rearm);
        }

        private static SimTestResult CosDegreesIsAccurate()
        {
            double worst = 0;
            foreach (int degrees in new[] { 0, 10, 35, 50, 89, 90, 91, 120, 145, 179, 180, -35, 270, 400 })
            {
                double exact = Math.Cos(degrees * Math.PI / 180.0);
                double got = FixAngles.CosDegrees(Fix64.FromInt(degrees)).ToDouble();
                worst = Math.Max(worst, Math.Abs(exact - got));
            }

            return new SimTestResult("Fixed-point cos for angle windows is accurate", worst < 1e-4,
                $"worst error {worst:E2} over 0..400 degrees");
        }

        /// <summary>
        /// The live GetAction: weights by score among the options whose distance AND facing windows fit, and
        /// a roll of exactly the total picks nothing. Scores 1 and 3 fit -> 20% / 60% / 20% none; an option out
        /// of range and one that only fits behind the boss never fire while the player stands in front.
        /// </summary>
        private static SimTestResult WeightedPickFollowsScoresAndWindows()
        {
            var world = new SimWorld(7);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.FromInt(3)));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));
            world.FaceToward(boss, world.Bodies[player].Position, Fix64.One);

            var brain = new EnemyBrain(boss, WeightedArchetype(-1,
                Option(10, 0f, 5f, 1, -35f, 35f),
                Option(11, 0f, 5f, 3, -35f, 35f),
                Option(12, 4f, 8f, 50),              // out of range at 3 m
                Option(13, 0f, 5f, 50, 90f, 180f))); // only behind
            var wander = new SeededWander(1, Fix64.FromInt(5));

            var counts = new Dictionary<int, int>();
            const int draws = 5000;
            for (int i = 0; i < draws; i++)
            {
                world.Bodies[boss].AttackId = -1;
                world.Bodies[boss].AttackCooldown = 0;
                int id = brain.Think(world, wander).StartAttackId;
                counts[id] = counts.TryGetValue(id, out int n) ? n + 1 : 1;
            }

            double Share(int id) => counts.TryGetValue(id, out int n) ? n / (double)draws : 0;
            bool weights = Math.Abs(Share(10) - 0.2) < 0.03 && Math.Abs(Share(11) - 0.6) < 0.03 && Math.Abs(Share(-1) - 0.2) < 0.03;
            bool windows = Share(12) == 0 && Share(13) == 0;

            // Turn the boss around: now only the behind-only move fits (or nothing, on the top roll).
            world.FaceToward(boss, new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.FromInt(-10)), Fix64.One);
            int behindPicks = 0, wrong = 0;
            for (int i = 0; i < 500; i++)
            {
                world.Bodies[boss].AttackId = -1;
                world.Bodies[boss].AttackCooldown = 0;
                int id = brain.Think(world, wander).StartAttackId;
                if (id == 13) behindPicks++;
                else if (id != -1) wrong++;
            }

            return new SimTestResult("Boss picks its moves by score inside distance and angle windows",
                weights && windows && behindPicks > 400 && wrong == 0,
                $"in front: id10 {Share(10):P1} (want 20%), id11 {Share(11):P1} (60%), none {Share(-1):P1} (20%), " +
                $"out-of-window {Share(12) + Share(13):P1}; behind: {behindPicks}/500 behind-only, {wrong} wrong");
        }

        /// <summary>
        /// The live target rules: lock onto the nearest player in sight and keep it; when the 3 s retarget
        /// comes round, switch to whoever has hurt the boss most, however far.
        /// </summary>
        private static SimTestResult ThreatRetargetsToTheAttacker()
        {
            var world = new SimWorld(9);
            int near = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.FromInt(3)));
            int far = world.SpawnPlayer(1, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.FromInt(-8)));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            var brain = new EnemyBrain(boss, WeightedArchetype(-1));
            var wander = new SeededWander(1, Fix64.FromInt(5));

            brain.Think(world, wander);
            int first = world.Bodies[boss].TargetIndex;

            // Nobody has hurt it yet: the retarget keeps the current target.
            world.Bodies[boss].RetargetTimer = 0;
            brain.Think(world, wander);
            int stillFirst = world.Bodies[boss].TargetIndex;

            world.Bodies[far].ThreatTotal = Fix64.FromInt(40);
            world.Bodies[far].ThreatRecent = Fix64.FromInt(40);
            world.Bodies[far].LastThreatTick = world.Tick;

            // Before the timer is up nothing changes; when it is, the attacker wins.
            brain.Think(world, wander);
            int beforeTimer = world.Bodies[boss].TargetIndex;
            world.Bodies[boss].RetargetTimer = 0;
            brain.Think(world, wander);
            int after = world.Bodies[boss].TargetIndex;

            return new SimTestResult("Boss keeps its target and retargets by threat every 3 s",
                first == near && stillFirst == near && beforeTimer == near && after == far,
                $"first {first} (near {near}), no-threat retarget {stillFirst}, before timer {beforeTimer}, after {after} (far {far})");
        }

        /// <summary>
        /// A throw whose sword never comes back (the swing was cut short) leaves the boss unarmed; the brain
        /// then plays the recover-weapon attack, whose rearm frame hands the weapon back. Live soft-locked here.
        /// </summary>
        private static SimTestResult UnarmedBossFetchesItsWeapon()
        {
            var attacks = new AttackLibrary(BlankTable(20, disarm: 5), BlankTable(30, rearm: 10));
            var world = new SimWorld(11, attacks);
            world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.FromInt(4)));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            var brain = new EnemyBrain(boss, WeightedArchetype(1, Option(0, 0f, 10f, 1)));
            var wander = new SeededWander(1, Fix64.FromInt(5));
            var empty = new SimInput[1];

            bool sawUnarmed = false, recoveredWhileUnarmed = false, threwAgainUnarmed = false;
            for (int tick = 0; tick < 240; tick++)
            {
                EnemyIntent intent = brain.Think(world, wander);
                if (world.Bodies[boss].Unarmed && intent.StartAttackId == 1) recoveredWhileUnarmed = true;
                if (world.Bodies[boss].Unarmed && intent.StartAttackId == 0) threwAgainUnarmed = true;
                world.ApplyEnemyIntent(boss, intent);
                world.Step(empty);
                if (world.Bodies[boss].Unarmed) sawUnarmed = true;
                if (recoveredWhileUnarmed && !world.Bodies[boss].Unarmed && world.Bodies[boss].AttackId < 0) break;
            }

            bool armedAtEnd = !world.Bodies[boss].Unarmed;
            return new SimTestResult("Unarmed boss fetches its weapon before anything else",
                sawUnarmed && recoveredWhileUnarmed && !threwAgainUnarmed && armedAtEnd,
                $"went unarmed {sawUnarmed}, played recover {recoveredWhileUnarmed}, attacked unarmed {threwAgainUnarmed}, armed at end {armedAtEnd}");
        }

        private static int ActiveSwordsOf(SimWorld world, int owner)
        {
            int count = 0;
            foreach (SimBody body in world.Bodies)
                if (body.Active && body.Kind == BodyKind.Projectile && body.Sticky && body.Owner == owner) count++;
            return count;
        }

        /// <summary>The recall frame (live DestroyTrackedProjectile) removes the sword wherever it is.</summary>
        private static SimTestResult RecallRemovesTheThrownSword()
        {
            var attacks = new AttackLibrary(BlankTable(60, spawnFrame: 2, recall: 40));
            var world = new SimWorld(13, attacks);
            world.SpawnPlayer(0, new FixVector3(Fix64.FromInt(20), SimConfig.PlayerRadius, Fix64.FromInt(20)));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));
            world.StartAttack(boss, 0);

            var empty = new SimInput[1];
            int beforeRecall = 0;
            for (int tick = 0; tick < 50; tick++)
            {
                world.Step(empty);
                if (tick == 20) beforeRecall = ActiveSwordsOf(world, boss);
            }
            int afterRecall = ActiveSwordsOf(world, boss);

            return new SimTestResult("Recall frame removes the boss's thrown sword",
                beforeRecall == 1 && afterRecall == 0, $"swords out before recall {beforeRecall}, after {afterRecall}");
        }

        private static int AddSpell(SimWorld world, ProjectileKind kind, FixVector3 at, FixVector3 velocity)
        {
            ProjectileConfig config = world.Projectiles.Get(kind);
            return world.AddBody(new SimBody
            {
                Kind = BodyKind.Projectile,
                ProjectileKind = kind,
                Position = at,
                Velocity = velocity,
                Radius = config.Radius,
                InvMass = config.InvMass,
                Owner = -1,
                AttachedTo = -1,
                Lifetime = config.LifetimeTicks,
            });
        }

        /// <summary>The boss fireball is a trigger, like live: it deals its damage and vanishes, the ball does not budge.</summary>
        private static SimTestResult TriggerSpellHurtsWithoutPushing()
        {
            var world = new SimWorld(15);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.Zero));
            var empty = new SimInput[1];
            for (int i = 0; i < 30; i++) world.Step(empty); // settle

            // Thrown from above, as from the boss's raised hand, aimed at the ball's centre. (Level with the
            // ball it would graze the floor first and vanish there: it is destroyed on scenery, like live.)
            var from = new FixVector3(Fix64.FromInt(-3), Fix64.FromFloat(1.5f), Fix64.Zero);
            FixVector3 aim = (world.Bodies[player].Position - from).Normalized;
            int spell = AddSpell(world, ProjectileKind.EnemyFireball, from, aim * SimConfig.EnemyFireballSpeed);

            for (int i = 0; i < 20; i++) world.Step(empty);

            Fix64 lost = SimConfig.PlayerMaxHealth - world.Bodies[player].Health;
            Fix64 speed = world.Bodies[player].Velocity.Flat.Magnitude;
            bool gone = !world.Bodies[spell].Active;

            return new SimTestResult("Boss fireball is a trigger: damages, vanishes, never pushes",
                lost == SimConfig.EnemyFireballDamage && speed < Fix64.FromFloat(0.01f) && gone,
                $"health lost {lost.ToDouble():F2} (want {SimConfig.EnemyFireballDamage.ToDouble():F2}), ball speed {speed.ToDouble():F3} m/s, fireball gone {gone}");
        }

        /// <summary>The flame wave grows as it flies, passes through the ball, and hurts it once.</summary>
        private static SimTestResult FlameWaveGrowsAndHitsOnce()
        {
            var world = new SimWorld(17);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.Zero));
            var empty = new SimInput[1];
            for (int i = 0; i < 30; i++) world.Step(empty);

            int wave = AddSpell(world, ProjectileKind.FireWave,
                new FixVector3(Fix64.FromInt(-1), SimConfig.PlayerRadius, Fix64.Zero),
                new FixVector3(SimConfig.FireWaveSpeed, Fix64.Zero, Fix64.Zero));

            for (int i = 0; i < 20; i++) world.Step(empty);

            Fix64 lost = SimConfig.PlayerMaxHealth - world.Bodies[player].Health;
            Fix64 radius = world.Bodies[wave].Radius;
            Fix64 expected = SimConfig.FireWaveRadius + SimConfig.FireWaveRadiusGrowthPerSecond * SimConfig.DeltaTime * Fix64.FromInt(20);
            bool stillFlying = world.Bodies[wave].Active;
            Fix64 speed = world.Bodies[player].Velocity.Flat.Magnitude;

            return new SimTestResult("Flame wave grows, passes through and hurts once",
                lost == SimConfig.FireWaveDamage && radius == expected && stillFlying && speed < Fix64.FromFloat(0.01f),
                $"health lost {lost.ToDouble():F2} (want {SimConfig.FireWaveDamage.ToDouble():F2}), radius {radius.ToDouble():F3} " +
                $"(want {expected.ToDouble():F3}), still flying {stillFlying}, ball speed {speed.ToDouble():F3}");
        }

        /// <summary>
        /// A swing with two hit windows lands twice (the live collider is re-enabled, OnTriggerEnter fires
        /// again), each time for the damage baked from its collider rather than the global default.
        /// </summary>
        private static SimTestResult HitWindowReopensAndUsesBakedDamage()
        {
            const int frames = 40;
            var radii = new[] { Fix64.FromFloat(0.5f) };
            var offsets = new FixVector3[frames];
            var live = new bool[frames];
            var root = new FixVector3[frames];
            for (int f = 0; f < frames; f++)
            {
                offsets[f] = new FixVector3(Fix64.Zero, Fix64.Half, Fix64.FromFloat(1.5f));
                live[f] = (f >= 5 && f <= 10) || (f >= 20 && f <= 25);
            }
            var table = new AttackTable(frames, radii, offsets, live, root, damages: new[] { Fix64.FromInt(7) });

            var world = new SimWorld(19, new AttackLibrary(table));
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.FromFloat(1.6f)));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));
            world.FaceToward(boss, world.Bodies[player].Position, Fix64.One);
            world.StartAttack(boss, 0);

            var empty = new SimInput[1];
            for (int i = 0; i < frames + 2; i++) world.Step(empty);

            Fix64 lost = SimConfig.PlayerMaxHealth - world.Bodies[player].Health;
            return new SimTestResult("Second hit window lands again, for the baked collider damage",
                lost == Fix64.FromInt(14), $"health lost {lost.ToDouble():F1} (want 14 = two windows x 7)");
        }
    }
}
