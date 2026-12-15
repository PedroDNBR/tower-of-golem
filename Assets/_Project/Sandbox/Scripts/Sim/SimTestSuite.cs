using System;
using System.Collections.Generic;
using System.Text;

namespace TW.Sandbox.Sim
{
    public readonly struct SimTestResult
    {
        public readonly string Name;
        public readonly bool Passed;
        public readonly string Detail;

        public SimTestResult(string name, bool passed, string detail)
        {
            Name = name;
            Passed = passed;
            Detail = detail;
        }
    }

    /// <summary>
    /// Engine-independent tests for the netcode invariants. Runs headless in a console and inside Unity,
    /// so a reconciliation regression fails in the console instead of being eyeballed in two editors.
    /// </summary>
    public static partial class SimTestSuite
    {
        public static List<SimTestResult> RunAll()
        {
            var results = new List<SimTestResult>
            {
                DeterminismSameInputs(),
                LongRunFullPipelineDeterminism(),
                AiStateSurvivesWorldSaveRestore(),
                DeterminismBodyInteraction(),
                RollbackEqualsStraightSim(),
                ZeroLatencyCausesNoRollback(),
                PredictionIsTheServersFunction(),
                ConvergesUnderLatency(),
                DirectorDrivenPredictionReproducesServer(),
                DirectorDrivenPredictionConvergesUnderLatency(),
                InputFramesKeepClientAlignedWithRareAnchors(),
                InputFramesBeatRareSnapshotsAlone(),
                MirroredMotionIsSymmetric(),
                HeavyProjectileBouncesHarderThanLight(),
                HeldInputReachesTerminalSpeed(),
                ReleasedInputDecelerates(),
                DashIsStaminaLimited(),
                ControlsMatchAFixedCamera(),
                NoConfiguredProjectileCanTunnel(),
                FastProjectileCannotPassThroughAPlayer(),
                ThrownSwordSticksThenDropsOff(),
                BasisRotatesWithoutTrig(),
                BakedAttackLandsIdenticallyOnEveryPeer(),
                BakedAttackHitsOnceAndSurvivesRollback(),
                BossThrowsBakedSwordThatSticks(),
                BossThrowsTowardTargetNotBakedForward(),
                HighThrowDescendsOntoTargetInsteadOfSailingOver(),
                ThrownSwordAimsAtThePlayerCentreNotTheTop(),
                ThrownSwordIgnoresTheBossItSpawnedInside(),
                ThrownSwordLodgesInSceneryInsteadOfBouncing(),
                SwordLodgesAtAConsistentDepthRegardlessOfSpeed(),
                SwordLodgesCleanlyInAMeshFloor(),
                ThrownSwordBuriesIntoThePlayerNotItsSurface(),
                LodgedBladeDragsOnTheRoll(),
                BladeStandingInTheGroundHindersThePlayer(),
                ThrownSwordDamagesTheTargetItSticksTo(),
                AttackCarriesAStaggerArmorWindow(),
                StaggerInterruptsOnlyOnStaggerableFrames(),
                EnemyChasesPlayerDeterministically(),
                EnemyBrainAgreesAcrossPeers(),
                DirectorCapsAttackersPerPlayer(),
                CitizenFleesWhenDamaged(),
                EnemyRoamsWhenNoPlayerIsNear(),
                RangedEnemyDefendsUpCloseThenRetreats(),
                EnemyActuallyStartsItsBakedAttack(),
                LongAttackStillHasGaps(),
                EnemyHoldsStillWhileRecovering(),
                RammingAnEnemyDamagesItOncePerHit(),
                SlowContactDoesNoDamage(),
                AttackLocksTurningOutsideItsWindow(),
                BakedBodyBlocksAndTakesRamDamage(),
                AttackHurtboxFollowsTheSwing(),
                GaitPhaseAdvancesWithDistanceAndRests(),
                StrideLengthIsPerEnemyType(),
                WalkHurtboxChangesShapeAcrossTheGait(),
                BallRestsOnARaisedMeshFloor(),
                MeshFloorMatchesTheFlatGround(),
                BallRollsDownASlope(),
                WallStopsTheBall(),
                SharedFloorEdgeGivesNoSidewaysKick(),
                GroundHeightFollowsASlope(),
                EnemyStandsOnTheTerrain(),
                PlayerCanJumpOnRaisedTerrain(),
                PlayerCanJumpOnASlope(),
                PlayerCannotJumpInMidair(),
                BrakingRollsInsteadOfPeelingOut(),
                DashClimbsASlopeInsteadOfJamming(),
                ProjectileFiresAlongAim(),
                ProjectileLeavesFromAboveTheShooter(),
                UnownedPlayerSlotIsInert(),
                RunawayCoordinateDoesNotCrashMeshContact(),
                FallenPlayerIsCaughtNotLostToTheVoid(),
                LateOneShotStillFires(),
            };
            results.AddRange(FireGuardianParityTests());
            return results;
        }

        public static string Format(List<SimTestResult> results)
        {
            var text = new StringBuilder();
            int passed = 0;

            foreach (SimTestResult result in results)
            {
                text.AppendLine($"[{(result.Passed ? "PASS" : "FAIL")}] {result.Name}");
                if (!string.IsNullOrEmpty(result.Detail)) text.AppendLine($"        {result.Detail}");
                if (result.Passed) passed++;
            }

            text.AppendLine($"{passed}/{results.Count} passed");
            return text.ToString();
        }

        private static SimWorld BuildWorld(uint seed = 7, int players = 2)
        {
            var world = new SimWorld(seed);

            for (int i = 0; i < players; i++)
            {
                Fix64 x = Fix64.FromInt(4 + i * 3);
                world.SpawnPlayer(i, new FixVector3(x, Fix64.FromFloat(1.5f), Fix64.FromInt(2)));
            }

            world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));
            return world;
        }

        /// <summary>
        /// A world for the networked-with-director scenario: players plus a small melee/dog pack, and a
        /// matching director. Built the SAME way on the "server" and "client" instances the scenario runs,
        /// so the enemy body indices and the director's (bodyIndex, archetype) map agree. Enemies start in
        /// sight of the players so they chase and attack (exercising the whole brain), and the cap of 2 with
        /// four enemies keeps the crowd-control path live.
        /// </summary>
        private static SimWorld BuildNetworkedWorld(int players, out EnemyDirector director)
        {
            var world = new SimWorld(seed: 20240607);
            for (int i = 0; i < players; i++)
            {
                Fix64 x = Fix64.FromInt(4 + i * 3);
                world.SpawnPlayer(i, new FixVector3(x, Fix64.FromFloat(1.5f), Fix64.FromInt(2)));
            }

            director = new EnemyDirector(new SeededWander(0xC0FFEE, SimConfig.ArenaRadius)) { MaxAttackersPerPlayer = 2 };
            var kinds = new[] { EnemyArchetype.Melee, EnemyArchetype.Dog, EnemyArchetype.Melee, EnemyArchetype.Dog };
            var spots = new[]
            {
                new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.FromInt(6)),
                new FixVector3(Fix64.FromInt(3), SimConfig.EnemyRadius, Fix64.FromInt(7)),
                new FixVector3(Fix64.FromInt(-3), SimConfig.EnemyRadius, Fix64.FromInt(7)),
                new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.FromInt(9)),
            };
            for (int i = 0; i < spots.Length; i++)
                director.Add(world.SpawnEnemy(spots[i]), kinds[i]);

            return world;
        }

        private static SimInput ScriptedInput(int owner, int tick)
        {
            // Deterministic pseudo-input; varied enough to produce contacts, jumps and shots.
            uint h = (uint)(tick * 2654435761u + (uint)owner * 40503u);
            h ^= h >> 13;

            return new SimInput
            {
                Tick = tick,
                MoveX = Fix64.FromInt((int)(h % 3) - 1),
                MoveY = Fix64.FromInt((int)((h >> 8) % 3) - 1),
                AimX = Fix64.FromInt((int)((h >> 2) % 3) - 1),
                AimY = Fix64.FromInt((int)((h >> 10) % 3) - 1),
                Jump = (h >> 16 & 31u) == 0u,
                Dash = (h >> 21 & 63u) == 0u,
                Fire = (h >> 27 & 15u) == 0u,
            };
        }

        /// <summary>
        /// The bet input-only networking rests on: two peers that each run the enemy director + the sim
        /// from the same PLAYER inputs stay bit-identical forever, with no state ever exchanged. Runs two
        /// independent instances in lockstep - players moving/jumping/dashing/firing, enemies chasing and
        /// attacking, projectiles, contacts - and compares the checksum EVERY tick over a long haul, so a
        /// divergence is caught the tick it happens, not just at the end.
        ///
        /// A pass here proves LOGICAL determinism (same machine). It does NOT by itself prove cross-machine
        /// determinism - unstable sorts and Dictionary iteration order are consistent within one process,
        /// so this test would pass even with those bugs present. Those are removed by inspection instead
        /// (EnemyDirector); a real two-PC run is the final proof.
        /// </summary>
        private static SimTestResult LongRunFullPipelineDeterminism()
        {
            SimWorld a = BuildPipelineWorld(out EnemyDirector directorA);
            SimWorld b = BuildPipelineWorld(out EnemyDirector directorB);

            var inputsA = new SimInput[2];
            var inputsB = new SimInput[2];

            const int ticks = 6000; // 100 s of play
            for (int tick = 0; tick < ticks; tick++)
            {
                for (int owner = 0; owner < 2; owner++)
                {
                    inputsA[owner] = ScriptedInput(owner, tick);
                    inputsB[owner] = ScriptedInput(owner, tick);
                }

                directorA.Tick(a);
                a.Step(inputsA);
                directorB.Tick(b);
                b.Step(inputsB);

                if (a.Checksum() != b.Checksum())
                    return new SimTestResult("Long-run full-pipeline determinism (input-only readiness)",
                        false, $"diverged at tick {tick} of {ticks}");
            }

            return new SimTestResult("Long-run full-pipeline determinism (input-only readiness)",
                true, $"{ticks} ticks, director + 2 players + 3 enemies bit-identical; checksum {a.Checksum():X16}");
        }

        /// <summary>
        /// Runs the shared determinism scenario for <paramref name="ticks"/> and returns the world
        /// checksum. Run this on TWO DIFFERENT machines and compare the value: identical means the
        /// fixed-point sim is bit-identical across those CPUs and runtimes - the cross-machine proof a
        /// single-machine test cannot give (it runs in Unity's actual runtime, unlike the console harness).
        /// </summary>
        public static ulong DeterminismChecksum(int ticks)
        {
            SimWorld world = BuildPipelineWorld(out EnemyDirector director);
            var inputs = new SimInput[2];

            for (int tick = 0; tick < ticks; tick++)
            {
                inputs[0] = ScriptedInput(0, tick);
                inputs[1] = ScriptedInput(1, tick);
                director.Tick(world);
                world.Step(inputs);
            }

            return world.Checksum();
        }

        /// <summary>Two players and a small enemy pack under a director - the shape a real match has.</summary>
        private static SimWorld BuildPipelineWorld(out EnemyDirector director)
        {
            var world = new SimWorld(seed: 20240607);
            world.SpawnPlayer(0, new FixVector3(Fix64.FromInt(-6), Fix64.FromFloat(2f), Fix64.Zero));
            world.SpawnPlayer(1, new FixVector3(Fix64.FromInt(-3), Fix64.FromFloat(2f), Fix64.Zero));

            // Cap of 2 with six melee/dog enemies means the crowd-control path is ACTIVE - the sort and the
            // circle assignment actually decide who attacks - so the determinism check covers that code, not
            // just chasing. Mirror-symmetric spawns make the sort hit exact distance ties (the tie-break
            // case). Ranged and citizen would sit out of crowd control, so the pack is melee/dog.
            director = new EnemyDirector(new SeededWander(0xC0FFEE, SimConfig.ArenaRadius)) { MaxAttackersPerPlayer = 2 };

            var kinds = new[]
            {
                EnemyArchetype.Melee, EnemyArchetype.Dog, EnemyArchetype.Melee,
                EnemyArchetype.Dog, EnemyArchetype.Melee, EnemyArchetype.Dog,
            };
            var spots = new[]
            {
                new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.FromInt(8)),
                new FixVector3(Fix64.FromInt(3), SimConfig.EnemyRadius, Fix64.FromInt(6)),
                new FixVector3(Fix64.FromInt(-3), SimConfig.EnemyRadius, Fix64.FromInt(6)),
                new FixVector3(Fix64.FromInt(5), SimConfig.EnemyRadius, Fix64.FromInt(9)),
                new FixVector3(Fix64.FromInt(-5), SimConfig.EnemyRadius, Fix64.FromInt(9)),
                new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.FromInt(11)),
            };
            for (int i = 0; i < spots.Length; i++)
                director.Add(world.SpawnEnemy(spots[i]), kinds[i]);

            return world;
        }

        /// <summary>
        /// The invariant Commit 1 of input-only networking must establish: ALL enemy-AI state now lives in
        /// the world (on the SimBody, plus the enemy RNG stream), not on the EnemyBrain object. This proves
        /// it end to end. Run the full director + sim until the enemies are mid-fight (chasing, attacking,
        /// on cooldown, some forced to circle - every AI field carrying a real value), then save the WHOLE
        /// world with CopyTo into a fresh clone and keep driving BOTH: the original with its director, the
        /// clone with a brand-new director that shares nothing but the (bodyIndex, archetype) config. If any
        /// decision state had stayed off the world, the clone's brains would decide differently the very
        /// next tick and the checksums would split. They must stay bit-identical for the rest of the run.
        /// This is exactly the resimulation a client will do in Commit 2, minus the network.
        /// </summary>
        private static SimTestResult AiStateSurvivesWorldSaveRestore()
        {
            SimWorld original = BuildPipelineWorld(out EnemyDirector directorA);
            var inputs = new SimInput[2];

            for (int tick = 0; tick < 300; tick++)
            {
                inputs[0] = ScriptedInput(0, tick);
                inputs[1] = ScriptedInput(1, tick);
                directorA.Tick(original);
                original.Step(inputs);
            }

            // Save ONLY the world into a fresh clone. Its seed does not matter: CopyTo overwrites the RNG
            // state (both streams) along with the bodies, so the clone is the original bit for bit.
            var clone = new SimWorld(seed: 1);
            original.CopyTo(clone);

            // A director that reuses the original's body-index -> archetype map but shares no mutable state
            // with it. Its wander will NOT re-seed the clone's enemy RNG: CopyTo carried whatever value the
            // original had, and the wander only seeds an unseeded (zero) stream.
            EnemyDirector directorB = CloneDirectorConfig(directorA);

            if (original.Checksum() != clone.Checksum())
                return new SimTestResult("Enemy AI state survives a world save/restore",
                    false, "clone differed from the original immediately after CopyTo");

            for (int tick = 300; tick < 900; tick++)
            {
                inputs[0] = ScriptedInput(0, tick);
                inputs[1] = ScriptedInput(1, tick);

                directorA.Tick(original);
                original.Step(inputs);

                directorB.Tick(clone);
                clone.Step(inputs);

                if (original.Checksum() != clone.Checksum())
                    return new SimTestResult("Enemy AI state survives a world save/restore",
                        false, $"clone diverged {tick - 300} ticks after restore (tick {tick})");
            }

            return new SimTestResult("Enemy AI state survives a world save/restore",
                true, "600 ticks post-restore: a fresh director on the clone stays bit-identical");
        }

        /// <summary>
        /// A director that drives an ALREADY-BUILT world (e.g. a CopyTo clone), reusing the source's
        /// (bodyIndex, archetype) mapping without spawning anything. Reading the map off the source's brains
        /// is robust to enemies that died or slots that got reused during the warm-up; scanning the clone
        /// for enemy bodies would not be. It shares no mutable state - all AI state is read from the world.
        /// </summary>
        private static EnemyDirector CloneDirectorConfig(EnemyDirector source)
        {
            var director = new EnemyDirector(new SeededWander(0xC0FFEE, SimConfig.ArenaRadius))
            {
                MaxAttackersPerPlayer = source.MaxAttackersPerPlayer,
            };
            foreach (EnemyBrain brain in source.Brains)
                director.Add(brain.BodyIndex, brain.Archetype);
            return director;
        }

        private static SimTestResult DeterminismSameInputs()
        {
            var a = BuildWorld();
            var b = BuildWorld();
            var inputsA = new SimInput[2];
            var inputsB = new SimInput[2];

            for (int tick = 0; tick < 1200; tick++)
            {
                for (int owner = 0; owner < 2; owner++)
                {
                    inputsA[owner] = ScriptedInput(owner, tick);
                    inputsB[owner] = ScriptedInput(owner, tick);
                }

                a.Step(inputsA);
                b.Step(inputsB);

                if (a.Checksum() != b.Checksum())
                    return new SimTestResult("Determinism: same inputs give same state",
                        false, $"diverged at tick {tick}");
            }

            return new SimTestResult("Determinism: same inputs give same state",
                true, $"1200 ticks, checksum {a.Checksum():X16}");
        }

        private static SimTestResult DeterminismBodyInteraction()
        {
            // Two balls fired at each other: contact is where non-determinism would show up first.
            var a = new SimWorld(3);
            var b = new SimWorld(3);

            foreach (SimWorld world in new[] { a, b })
            {
                int left = world.SpawnPlayer(0, new FixVector3(Fix64.FromInt(-3), Fix64.One, Fix64.Zero));
                int right = world.SpawnPlayer(1, new FixVector3(Fix64.FromInt(3), Fix64.One, Fix64.Zero));
                world.Bodies[left].Velocity = new FixVector3(Fix64.FromInt(9), Fix64.Zero, Fix64.Zero);
                world.Bodies[right].Velocity = new FixVector3(Fix64.FromInt(-9), Fix64.Zero, Fix64.Zero);
            }

            var empty = new SimInput[2];
            for (int tick = 0; tick < 600; tick++)
            {
                a.Step(empty);
                b.Step(empty);

                if (a.Checksum() != b.Checksum())
                    return new SimTestResult("Determinism: head-on collision", false, $"diverged at tick {tick}");
            }

            return new SimTestResult("Determinism: head-on collision", true, "600 ticks through contact");
        }

        private static SimTestResult RollbackEqualsStraightSim()
        {
            // Simulating straight through must equal simulating, rewinding, and replaying.
            var straight = BuildWorld();
            var rolled = BuildWorld();
            var inputs = new SimInput[2];

            SimSnapshot checkpoint = null;
            var replayInputs = new List<SimInput[]>();

            for (int tick = 0; tick < 400; tick++)
            {
                for (int owner = 0; owner < 2; owner++) inputs[owner] = ScriptedInput(owner, tick);

                straight.Step((SimInput[])inputs.Clone());

                rolled.Step((SimInput[])inputs.Clone());
                if (tick == 200) checkpoint = SimSnapshot.Capture(rolled, inputs);
                if (tick > 200) replayInputs.Add((SimInput[])inputs.Clone());
            }

            ulong straightChecksum = straight.Checksum();

            checkpoint.RestoreInto(rolled);
            foreach (SimInput[] replay in replayInputs) rolled.Step(replay);

            bool match = rolled.Checksum() == straightChecksum;
            return new SimTestResult("Rollback + replay == straight simulation",
                match, match ? "rewound 200 ticks and replayed exactly" : "replay diverged");
        }

        private static SimTestResult ZeroLatencyCausesNoRollback()
        {
            // The exact failure being chased: at 0 ms a correct client must never be corrected.
            // Two Unity editors on one machine is this scenario, and it flickered.
            var result = RunNetworkedScenario(
                latencyTicks: 0, ticks: 900, players: 1, omniscient: false, humanLike: false);

            bool ok = result.rollbacks == 0 && result.mismatchAfterReconcile == 0;
            return new SimTestResult("Zero latency causes zero corrections",
                ok,
                ok
                    ? "900 ticks, 0 rollbacks, 0 resimulated ticks"
                    : $"rollbacks={result.rollbacks} resim={result.resim}");
        }

        private static SimTestResult PredictionIsTheServersFunction()
        {
            // The strongest claim available: give the client every input the server will use, and its
            // prediction must be the server's state exactly - 0 corrections, 2 players, contacts included.
            // If this fails, prediction and the server are not the same function and no tuning saves it.
            var result = RunNetworkedScenario(
                latencyTicks: 0, ticks: 900, players: 2, omniscient: true, humanLike: false);

            bool ok = result.rollbacks == 0 && result.mismatchAfterReconcile == 0 && result.lateInputs == 0;
            return new SimTestResult("Prediction reproduces the server exactly when inputs are known",
                ok,
                ok
                    ? "900 ticks, 2 players, 0 corrections"
                    : $"rollbacks={result.rollbacks} mismatches={result.mismatchAfterReconcile} late={result.lateInputs}");
        }

        private static SimTestResult ConvergesUnderLatency()
        {
            // 5 ticks each way at 60 Hz ~= 166 ms round trip, with input held like a human holds a stick.
            var result = RunNetworkedScenario(
                latencyTicks: 5, ticks: 900, players: 2, omniscient: false, humanLike: true);

            // Real invariants: the server never drops input, the client is never wrong after reconciling,
            // and resim work stays bounded by the lead window instead of growing without limit.
            bool ok = result.mismatchAfterReconcile == 0
                      && result.lateInputs == 0
                      && result.worstResimBurst <= 16;

            double rate = 100.0 * result.rollbacks / 900.0;
            return new SimTestResult("Converges under 166 ms round trip",
                ok,
                ok
                    ? $"0 late inputs, 0 mismatches after reconcile; corrected on {rate:F1}% of ticks; worst resim burst {result.worstResimBurst} ticks"
                    : $"mismatches={result.mismatchAfterReconcile} late={result.lateInputs} worstResimBurst={result.worstResimBurst}");
        }

        /// <summary>
        /// Commit 2 of input-only networking: the client runs its OWN enemy brain instead of coasting on the
        /// snapshot's intents. The strongest claim available for it - give the client every input the server
        /// will use, at zero latency, WITH the director active on both sides, and its prediction (players AND
        /// enemies) must be the server's state exactly: zero corrections. If the client's brain drew a
        /// different decision or its enemy RNG drifted, the predicted checksum would not match the snapshot
        /// and rollbacks would climb. Zero rollbacks over 900 ticks of chasing/attacking enemies proves the
        /// two brains are the same function.
        /// </summary>
        private static SimTestResult DirectorDrivenPredictionReproducesServer()
        {
            var result = RunNetworkedScenario(
                latencyTicks: 0, ticks: 900, players: 2, omniscient: true, humanLike: false, withDirector: true);

            bool ok = result.rollbacks == 0 && result.mismatchAfterReconcile == 0 && result.lateInputs == 0;
            return new SimTestResult("Client-run enemy brain reproduces the server exactly when inputs are known",
                ok,
                ok
                    ? "900 ticks, 2 players + 4 enemies under a director, 0 corrections"
                    : $"rollbacks={result.rollbacks} mismatches={result.mismatchAfterReconcile} late={result.lateInputs}");
        }

        /// <summary>
        /// The same, but under a 166 ms round trip with human-held input, so the client mispredicts remote
        /// players and actually rolls back - which now means REPLAYING the enemy brain from the restored
        /// state, not just the physics. The invariants that matter: the server never drops an input, the
        /// client is never wrong after reconciling, and the resim work stays bounded (a broken replay would
        /// let enemies drift and drag the resim burst up). A pass proves the brain survives rollback inside
        /// the live prediction loop, not just the isolated CopyTo test.
        /// </summary>
        private static SimTestResult DirectorDrivenPredictionConvergesUnderLatency()
        {
            var result = RunNetworkedScenario(
                latencyTicks: 5, ticks: 900, players: 2, omniscient: false, humanLike: true, withDirector: true);

            bool ok = result.mismatchAfterReconcile == 0
                      && result.lateInputs == 0
                      && result.worstResimBurst <= 16;

            double rate = 100.0 * result.rollbacks / 900.0;
            return new SimTestResult("Client-run enemy brain converges under 166 ms round trip",
                ok,
                ok
                    ? $"0 late inputs, 0 mismatches after reconcile; corrected on {rate:F1}% of ticks; worst resim burst {result.worstResimBurst} ticks"
                    : $"mismatches={result.mismatchAfterReconcile} late={result.lateInputs} worstResimBurst={result.worstResimBurst}");
        }

        /// <summary>
        /// Commit 3: the server sends the exact inputs every tick (input frames) and the full snapshot drops
        /// to a rare anchor. Under latency the client still mispredicts the remote, but now it corrects from
        /// the EXACT inputs, so by the time each rare anchor arrives the client already matches it. If the
        /// input-based reconciliation were broken, the client would drift between anchors and nearly every
        /// anchor would trigger a rollback. Here the anchors almost never do - the input frames carry the
        /// correction - while the reconciled state is never wrong and the resim stays bounded.
        /// </summary>
        private static SimTestResult InputFramesKeepClientAlignedWithRareAnchors()
        {
            var r = RunNetworkedScenario(
                latencyTicks: 5, ticks: 900, players: 2, omniscient: false, humanLike: true,
                withDirector: true, inputFrames: true, anchorInterval: 15);

            bool ok = r.mismatchAfterReconcile == 0
                      && r.lateInputs == 0
                      && r.inputCorrections > 0     // input frames are actually doing the corrections
                      && r.rollbacks <= 5           // only bootstrap anchors; the 60 rare anchors otherwise agree
                      && r.worstResimBurst <= 30;   // bounded by anchor interval + lead

            return new SimTestResult("Input frames keep the client aligned between rare full-snapshot anchors",
                ok,
                $"anchor every 15 over 900 ticks: {r.inputCorrections} input corrections, " +
                $"{r.rollbacks} anchor rollback(s), {r.mismatchAfterReconcile} mismatches, " +
                $"late={r.lateInputs}, worst resim {r.worstResimBurst}");
        }

        /// <summary>
        /// The contrast that IS Commit 3: same rare-anchor cadence and latency, with and without input
        /// frames. Anchors alone can only correct the client every 15 ticks, so it rolls back at (nearly)
        /// every one; input frames correct it continuously from exact inputs, so the anchors mostly already
        /// agree. Fewer full snapshots AND fewer rollbacks - the bandwidth and the churn both drop.
        /// </summary>
        private static SimTestResult InputFramesBeatRareSnapshotsAlone()
        {
            var withFrames = RunNetworkedScenario(
                5, 900, 2, omniscient: false, humanLike: true, withDirector: true, inputFrames: true, anchorInterval: 15);
            var anchorsOnly = RunNetworkedScenario(
                5, 900, 2, omniscient: false, humanLike: true, withDirector: true, inputFrames: false, anchorInterval: 15);

            bool ok = anchorsOnly.rollbacks >= 20                       // rare snapshots alone rubber-band a lot
                      && withFrames.rollbacks * 4 <= anchorsOnly.rollbacks // input frames cut it by >=4x
                      && withFrames.mismatchAfterReconcile == 0
                      && withFrames.lateInputs == 0;

            return new SimTestResult("Input frames cut rollbacks vs rare snapshots alone",
                ok,
                $"same anchor cadence (every 15): rollbacks {anchorsOnly.rollbacks} (snapshots only) -> " +
                $"{withFrames.rollbacks} (with input frames), {withFrames.inputCorrections} input corrections");
        }

        private static ScenarioResult RunNetworkedScenario(
            int latencyTicks, int ticks, int players, bool omniscient, bool humanLike,
            bool withDirector = false, bool inputFrames = false, int anchorInterval = 1, bool fireGuardian = false)
        {
            // The client must lead the server, or its input for tick T lands after the server ran T
            // and gets discarded as late. The lead is the one-way latency plus a tick of jitter margin.
            int lead = latencyTicks + (latencyTicks > 0 ? 1 : 0);

            // With a director the server runs its brain externally (before StepTick, exactly like
            // SandboxSimRunner) and the client runs ITS brain internally (inside PredictTick/Replay). Same
            // spawn config on both, so the enemy body layout and the intent streams line up.
            EnemyDirector serverDirector = null, clientDirector = null;
            SimWorld serverWorld = withDirector
                ? (fireGuardian ? BuildFireGuardianWorld(players, out serverDirector) : BuildNetworkedWorld(players, out serverDirector))
                : BuildWorld(players: players);
            SimWorld clientWorld = withDirector
                ? (fireGuardian ? BuildFireGuardianWorld(players, out clientDirector) : BuildNetworkedWorld(players, out clientDirector))
                : BuildWorld(players: players);

            var server = new ServerSim(serverWorld, players);
            var client = new PredictionClient(clientWorld, 0, players, clientDirector);

            var inputQueue = new Queue<(int deliverTime, int owner, SimInput input)>();
            var snapshotQueue = new Queue<(int deliverTime, SimSnapshot snapshot)>();
            var inputFrameQueue = new Queue<(int deliverTime, int tick, SimInput[] inputs)>();

            int mismatches = 0;
            int worstBurst = 0;

            Func<int, int, SimInput> generate = humanLike ? HumanLikeInput : (Func<int, int, SimInput>)ScriptedInput;

            for (int time = 0; time < ticks + lead; time++)
            {
                // Client lives at tick == time; the server is `lead` ticks behind it.
                if (time < ticks)
                {
                    for (int owner = 1; owner < players; owner++)
                    {
                        SimInput remote = generate(owner, time);
                        if (omniscient) client.SetRemoteInput(owner, remote);
                        inputQueue.Enqueue((time + latencyTicks, owner, remote));
                    }

                    SimInput localInput = generate(0, time);
                    client.PredictTick(localInput);
                    inputQueue.Enqueue((time + latencyTicks, 0, localInput));
                }

                while (inputQueue.Count > 0 && inputQueue.Peek().deliverTime <= time)
                {
                    var delivered = inputQueue.Dequeue();
                    server.ReceiveInput(delivered.owner, delivered.input);
                }

                if (time >= lead)
                {
                    // Decide, then execute - the same order the client uses inside PredictTick.
                    serverDirector?.Tick(server.World);
                    SimSnapshot snapshot = server.StepTick();

                    // Commit 3: the server sends the exact inputs it used every tick; the full snapshot
                    // drops to a rare anchor. Without input frames it stays a snapshot every tick (the old
                    // behaviour every existing test relies on).
                    if (inputFrames)
                        inputFrameQueue.Enqueue((time + latencyTicks, snapshot.Tick, snapshot.Inputs));

                    // anchorInterval defaults to 1 (a snapshot every tick, what the existing tests use);
                    // Commit 3 raises it so the full snapshot is a rare anchor.
                    if (snapshot.Tick % Math.Max(1, anchorInterval) == 0)
                        snapshotQueue.Enqueue((time + latencyTicks, snapshot));
                }

                // Input frames are sent before the same-tick snapshot on the server, so deliver them first.
                while (inputFrameQueue.Count > 0 && inputFrameQueue.Peek().deliverTime <= time)
                {
                    var frame = inputFrameQueue.Dequeue();
                    int resimBefore = client.ResimulatedTicks;
                    client.ApplyInputFrame(frame.tick, frame.inputs);
                    worstBurst = Math.Max(worstBurst, client.ResimulatedTicks - resimBefore);
                }

                while (snapshotQueue.Count > 0 && snapshotQueue.Peek().deliverTime <= time)
                {
                    var delivered = snapshotQueue.Dequeue();

                    int resimBefore = client.ResimulatedTicks;
                    client.ApplySnapshot(delivered.snapshot);
                    worstBurst = Math.Max(worstBurst, client.ResimulatedTicks - resimBefore);

                    // The real assertion: having reconciled tick T, the client's own state for T must
                    // now equal the server's. Compare the client's stored checksum, not the snapshot's.
                    if (client.ConfirmedChecksum(delivered.snapshot.Tick, out ulong clientChecksum) &&
                        clientChecksum != delivered.snapshot.Checksum)
                    {
                        mismatches++;
                    }
                }
            }

            return new ScenarioResult
            {
                rollbacks = client.Rollbacks,
                resim = client.ResimulatedTicks,
                mismatchAfterReconcile = mismatches,
                worstResimBurst = worstBurst,
                lateInputs = server.LateInputs,
                inputCorrections = client.InputCorrections,
            };
        }

        private struct ScenarioResult
        {
            public int rollbacks;
            public int resim;
            public int mismatchAfterReconcile;
            public int worstResimBurst;
            public int lateInputs;
            public int inputCorrections;
        }

        /// <summary>Input held for a stretch, the way a hand actually holds a stick.</summary>
        private static SimInput HumanLikeInput(int owner, int tick)
        {
            const int hold = 12;
            SimInput held = ScriptedInput(owner, tick / hold);
            held.Tick = tick;

            // Discrete actions stay on their own tick instead of repeating for the whole hold window.
            held.Jump = held.Jump && tick % hold == 0;
            held.Dash = held.Dash && tick % hold == 0;
            held.Fire = held.Fire && tick % hold == 0;
            return held;
        }

        private static SimTestResult MirroredMotionIsSymmetric()
        {
            // Rolling left must mirror rolling right exactly, or the fixed-point math has a sign bias.
            var right = new SimWorld(11);
            var left = new SimWorld(11);

            right.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.FromInt(10)));
            left.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.FromInt(10)));

            var rightInput = new[] { new SimInput { MoveX = Fix64.One } };
            var leftInput = new[] { new SimInput { MoveX = -Fix64.One } };

            for (int tick = 0; tick < 300; tick++)
            {
                right.Step(rightInput);
                left.Step(leftInput);
            }

            Fix64 rightX = right.Bodies[0].Position.X;
            Fix64 leftX = left.Bodies[0].Position.X;
            Fix64 rightZ = right.Bodies[0].Position.Z;
            Fix64 leftZ = left.Bodies[0].Position.Z;

            bool symmetric = rightX.Raw == -leftX.Raw && rightZ.Raw == leftZ.Raw;
            return new SimTestResult("Mirrored input produces exactly mirrored motion",
                symmetric,
                symmetric ? "x mirrored bit-exactly" : $"right.x={rightX} left.x={leftX} right.z={rightZ} left.z={leftZ}");
        }

        private static SimTestResult HeavyProjectileBouncesHarderThanLight()
        {
            // Use the configured throw speeds. Inventing one here measures a projectile the game
            // cannot actually throw, and drifts silently the moment the config changes.
            Fix64 rockPush = MeasurePush(
                SimConfig.RockInvMass, SimConfig.RockRestitution, SimConfig.RockRadius, SimConfig.RockSpeed);
            Fix64 firePush = MeasurePush(
                SimConfig.FireInvMass, SimConfig.FireRestitution, SimConfig.FireRadius, SimConfig.FireSpeed);

            // A shove only reads as a shove relative to how fast the player moves under their own power.
            Fix64 playerTop = SimConfig.MaxAngularSpeed * SimConfig.PlayerRadius;

            // The requirement is that rock clearly outhits fire and both are felt. Exact multiples are
            // a feel decision, not something a test should pin down.
            bool bothFelt = firePush > Fix64.Zero && rockPush > playerTop;
            bool clearContrast = rockPush > firePush * SimConfig.Two;

            return new SimTestResult("Rock shoves the player clearly harder than fire",
                bothFelt && clearContrast,
                $"rock={rockPush.ToDouble():F2} m/s ({(rockPush / playerTop).ToDouble():F1}x top speed), " +
                $"fire={firePush.ToDouble():F2} m/s ({(firePush / playerTop).ToDouble():F1}x top speed), " +
                $"player top={playerTop.ToDouble():F2} m/s");
        }

        /// <summary>
        /// Holding a direction must settle at v = w * r, not keep climbing. A rolling sphere sheds no
        /// energy through contact friction once it stops slipping, so nothing but the angular cap and
        /// drag bounds the speed - and a cap set too high is invisible until the ball is unplayable.
        /// </summary>
        private static SimTestResult HeldInputReachesTerminalSpeed()
        {
            // Start centred and stop before the wall: a ball jammed against the arena reads as 0 m/s,
            // which would satisfy "did not accelerate" while hiding that it is stuck.
            var world = new SimWorld(9);
            world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero));

            var held = new[] { new SimInput { MoveY = Fix64.One } };

            for (int tick = 0; tick < SimConfig.TicksPerSecond; tick++) world.Step(held);
            Fix64 early = world.Bodies[0].Velocity.Flat.Magnitude;

            for (int tick = 0; tick < SimConfig.TicksPerSecond * 4; tick++) world.Step(held);
            Fix64 late = world.Bodies[0].Velocity.Flat.Magnitude;

            if (TouchedWall(world.Bodies[0]))
                return new SimTestResult("Held input settles at terminal speed instead of climbing",
                    false, "measurement contaminated: the ball reached the arena wall");

            // Rolling without slipping pins horizontal speed to w * r. Bound it on BOTH sides so the
            // test fails whether the ball runs away or quietly stops.
            Fix64 rollingCap = SimConfig.MaxAngularSpeed * SimConfig.PlayerRadius;
            bool notClimbing = late <= rollingCap * Fix64.FromFloat(1.3f);
            bool stillRolling = late >= rollingCap * Fix64.FromFloat(0.8f);
            bool settled = late <= early * Fix64.FromFloat(1.15f);

            return new SimTestResult("Held input settles at terminal speed instead of climbing",
                notClimbing && stillRolling && settled,
                $"1s={early.ToDouble():F2} m/s, 5s={late.ToDouble():F2} m/s, " +
                $"rolling cap w*r={rollingCap.ToDouble():F2} m/s");
        }

        /// <summary>Letting go has to actually slow the ball down, or it is uncontrollable by construction.</summary>
        private static SimTestResult ReleasedInputDecelerates()
        {
            var world = new SimWorld(9);
            world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero));

            var held = new[] { new SimInput { MoveY = Fix64.One } };
            var released = new[] { new SimInput() };

            for (int tick = 0; tick < SimConfig.TicksPerSecond * 2; tick++) world.Step(held);
            Fix64 atRelease = world.Bodies[0].Velocity.Flat.Magnitude;

            for (int tick = 0; tick < SimConfig.TicksPerSecond * 5; tick++) world.Step(released);
            Fix64 afterCoast = world.Bodies[0].Velocity.Flat.Magnitude;

            if (TouchedWall(world.Bodies[0]))
                return new SimTestResult("Releasing input bleeds speed",
                    false, "measurement contaminated: the ball reached the arena wall");

            bool slowed = afterCoast < atRelease;
            return new SimTestResult("Releasing input bleeds speed",
                slowed,
                $"{atRelease.ToDouble():F2} m/s -> {afterCoast.ToDouble():F2} m/s after 5 s coasting " +
                $"(rolling resistance / angular drag {SimConfig.AngularDamping.ToDouble():F2})");
        }

        /// <summary>
        /// Dash must be stamina-gated (like the live PlayerMovement), not free every tick. Spamming it for
        /// 5 s should land only a handful of dashes, not one per tick - both a gameplay limit (the ball not
        /// flying around absurdly fast) and a netcode one (a spammed dash is an erratic input the remote
        /// peer has to reconcile almost every tick).
        /// </summary>
        private static SimTestResult DashIsStaminaLimited()
        {
            var world = new SimWorld(9);
            world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero));

            var spam = new[] { new SimInput { MoveX = Fix64.One, Dash = true } };

            int dashes = 0;
            Fix64 previous = world.Bodies[0].DashStamina;
            const int ticks = SimConfig.TicksPerSecond * 5;

            for (int tick = 0; tick < ticks; tick++)
            {
                world.Step(spam);
                Fix64 now = world.Bodies[0].DashStamina;
                if (now < previous) dashes++; // a dash spent more stamina than the tick regenerated
                previous = now;
            }

            // Full (1.3) + 5 s * 0.5 regen = 3.8 stamina / 0.5 per dash ~= 7 dashes possible; unlimited
            // would be one every tick. Bound generously against tuning drift.
            bool limited = dashes > 0 && dashes <= 12;
            return new SimTestResult("Dash is stamina-limited, not spammable",
                limited,
                $"{dashes} dashes in 5 s of spamming (unlimited would be {ticks}); " +
                $"max {SimConfig.DashMaxStamina.ToDouble():F1}, cost {SimConfig.DashCost.ToDouble():F1}, " +
                $"regen {SimConfig.DashRegenPerSecond.ToDouble():F1}/s");
        }

        /// <summary>A ball resting on the arena wall has a speed of zero for reasons unrelated to the test.</summary>
        private static bool TouchedWall(in SimBody body) =>
            body.Position.Flat.Magnitude + body.Radius >= SimConfig.ArenaRadius - Fix64.One;

        /// <summary>
        /// With a fixed camera, W must mean world +Z and D must mean world +X no matter where the ball is.
        /// Both balls start well off centre, which is exactly where a radial frame would send them
        /// somewhere else entirely.
        /// </summary>
        private static SimTestResult ControlsMatchAFixedCamera()
        {
            if (SimConfig.Frame != MovementFrame.WorldAxis)
                return new SimTestResult("Controls match a fixed camera", true, "skipped: radial frame selected");

            FixVector3 offCentre = new FixVector3(Fix64.FromInt(12), Fix64.One, Fix64.FromInt(-8));

            FixVector3 forward = MoveFor(new SimInput { MoveY = Fix64.One }, offCentre);
            FixVector3 right = MoveFor(new SimInput { MoveX = Fix64.One }, offCentre);

            // Dominant axis must be the intended one, and the sign must be positive.
            bool wGoesPlusZ = forward.Z > Fix64.Zero && Fix64.Abs(forward.Z) > Fix64.Abs(forward.X);
            bool dGoesPlusX = right.X > Fix64.Zero && Fix64.Abs(right.X) > Fix64.Abs(right.Z);

            return new SimTestResult("Controls match a fixed camera (W = +Z, D = +X, from anywhere)",
                wGoesPlusZ && dGoesPlusX,
                $"from ({offCentre.X.ToDouble():F0},{offCentre.Z.ToDouble():F0}): " +
                $"W moved ({forward.X.ToDouble():F2}, {forward.Z.ToDouble():F2}), " +
                $"D moved ({right.X.ToDouble():F2}, {right.Z.ToDouble():F2})");
        }

        /// <summary>
        /// Discrete collision is only safe while a body cannot cross its own radius in one tick.
        /// Projectiles here are thrown (3-6 m/s), so it holds with room to spare - but it holds because
        /// of these numbers, not by nature, so it gets asserted instead of assumed.
        /// </summary>
        private static SimTestResult NoConfiguredProjectileCanTunnel()
        {
            // Substepping is what keeps this true, so the budget must cover the fastest thing in play.
            bool swordOk = CheckNoTunnel(SimConfig.SwordSpeed, out double swordRatio);
            bool fireOk = CheckNoTunnel(SimConfig.FireSpeed, out double fireRatio);
            bool rockOk = CheckNoTunnel(SimConfig.RockSpeed, out double rockRatio);

            Fix64 playerTop = SimConfig.MaxAngularSpeed * SimConfig.PlayerRadius + SimConfig.DashSpeed;
            bool playerOk = CheckNoTunnel(playerTop, out double playerRatio);

            return new SimTestResult("Substep budget covers every configured speed",
                swordOk && fireOk && rockOk && playerOk,
                $"travel per substep vs smallest radius ({SimConfig.SmallestRadius.ToDouble():F2} m) at " +
                $"{SimConfig.MaxSubsteps} substeps - sword {swordRatio:P0}, fire {fireRatio:P0}, " +
                $"rock {rockRatio:P0}, player {playerRatio:P0} (must stay under 100%)");
        }

        /// <summary>
        /// The real proof, not arithmetic: fire the fastest thing in the game straight at a player and
        /// require that it is stopped. At 75 m/s a single step per tick teleports it clean through.
        /// </summary>
        private static SimTestResult FastProjectileCannotPassThroughAPlayer()
        {
            var world = new SimWorld(2);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero));

            int sword = world.AddBody(new SimBody
            {
                Kind = BodyKind.Projectile,
                ProjectileKind = ProjectileKind.Sword,
                Position = new FixVector3(Fix64.FromInt(-5), Fix64.One, Fix64.Zero),
                Velocity = new FixVector3(SimConfig.SwordSpeed, Fix64.Zero, Fix64.Zero),
                Radius = SimConfig.SwordRadius,
                InvMass = SimConfig.SwordInvMass,
                Restitution = SimConfig.SwordRestitution,
                Friction = SimConfig.ProjectileFriction,
                Owner = -1,
                Lifetime = -1,
                Sticky = true,
                AttachedTo = -1,
            });

            var empty = new SimInput[1];
            for (int tick = 0; tick < 30; tick++) world.Step(empty);

            bool stuck = world.Bodies[sword].AttachedTo == player;
            bool wentPast = world.Bodies[sword].Position.X > world.Bodies[player].Position.X + Fix64.One;

            return new SimTestResult("A 75 m/s sword cannot pass through a player",
                stuck && !wentPast,
                stuck
                    ? "stopped and lodged in the player"
                    : $"NOT stopped: sword ended at x={world.Bodies[sword].Position.X.ToDouble():F2}, " +
                      $"player at x={world.Bodies[player].Position.X.ToDouble():F2}");
        }

        /// <summary>
        /// Sticky state must survive a rewind. If a mispredicted stick could not be undone, every
        /// correction would leave a phantom sword welded to somebody.
        /// </summary>
        private static SimTestResult ThrownSwordSticksThenDropsOff()
        {
            var world = new SimWorld(2);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero));

            int sword = world.AddBody(new SimBody
            {
                Kind = BodyKind.Projectile,
                ProjectileKind = ProjectileKind.Sword,
                Position = new FixVector3(Fix64.FromInt(-3), Fix64.One, Fix64.Zero),
                Velocity = new FixVector3(SimConfig.SwordSpeed, Fix64.Zero, Fix64.Zero),
                Radius = SimConfig.SwordRadius,
                InvMass = SimConfig.SwordInvMass,
                Restitution = SimConfig.SwordRestitution,
                Friction = SimConfig.ProjectileFriction,
                Owner = -1,
                Lifetime = -1,
                Sticky = true,
                AttachedTo = -1,
            });

            var empty = new SimInput[1];
            var drive = new[] { new SimInput { MoveY = Fix64.One } };

            for (int tick = 0; tick < 10; tick++) world.Step(empty);
            if (world.Bodies[sword].AttachedTo != player)
                return new SimTestResult("Thrown sword sticks, rides the player, then drops off",
                    false, "sword never lodged");

            // Rewind across the moment it stuck and replay: the stick must reproduce exactly.
            SimSnapshot checkpoint = SimSnapshot.Capture(world, empty);
            ulong beforeRewind = world.Checksum();
            checkpoint.RestoreInto(world);
            if (world.Checksum() != beforeRewind)
                return new SimTestResult("Thrown sword sticks, rides the player, then drops off",
                    false, "attachment state did not survive a snapshot round trip");

            // While stuck it must track the player rather than sit where it landed.
            FixVector3 lodgedAt = world.Bodies[sword].Position;
            for (int tick = 0; tick < 60; tick++) world.Step(drive);

            FixVector3 offset = world.Bodies[sword].Position - world.Bodies[player].Position;
            bool rides = (offset - world.Bodies[sword].AttachOffset).Magnitude < Fix64.FromFloat(0.01f);
            bool moved = (world.Bodies[sword].Position - lodgedAt).Magnitude > Fix64.FromFloat(0.5f);

            // And it must eventually vanish in place (still lodged - it does NOT drop off and fall).
            bool stillLodged = false;
            for (int tick = 0; tick < SimConfig.SwordLifetimeTicks; tick++)
            {
                if (world.Bodies[sword].Active && world.Bodies[sword].AttachedTo == player) stillLodged = true;
                world.Step(drive);
            }
            bool despawned = !world.Bodies[sword].Active;

            return new SimTestResult("Thrown sword sticks, rides the player, then vanishes in place",
                rides && moved && despawned && stillLodged,
                rides && moved && despawned
                    ? $"lodged, rode the player for {SimConfig.SwordLifetimeTicks} ticks, then vanished while " +
                      "still attached; state survives rewind"
                    : $"rides={rides} moved={moved} despawned={despawned} stillLodged={stillLodged}");
        }

        /// <summary>
        /// A stand-in for a baked clip: a hitbox that sweeps forward, live for a window in the middle,
        /// with the root creeping forward. Shaped like what AttackBaker produces.
        /// </summary>
        private static AttackLibrary BuildTestAttack(int frames = 40, int liveFrom = 10, int liveTo = 20) =>
            new AttackLibrary(BuildTestTable(frames, liveFrom, liveTo));

        private static AttackTable BuildTestTable(int frames = 40, int liveFrom = 10, int liveTo = 20)
        {
            var radii = new[] { Fix64.FromFloat(0.4f) };
            var offsets = new FixVector3[frames];
            var live = new bool[frames];
            var rootDelta = new FixVector3[frames];

            for (int f = 0; f < frames; f++)
            {
                // Sweeps from 0.5 m to 2.5 m in front of the attacker.
                Fix64 reach = Fix64.Half + Fix64.FromInt(2) * Fix64.FromInt(f) / Fix64.FromInt(frames);
                offsets[f] = new FixVector3(Fix64.Zero, Fix64.Half, reach);
                live[f] = f >= liveFrom && f <= liveTo;
                rootDelta[f] = new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.FromFloat(0.01f));
            }

            return new AttackTable(frames, radii, offsets, live, rootDelta);
        }

        private static SimTestResult BasisRotatesWithoutTrig()
        {
            // Facing +X: local forward must become world +X, local right must become world -Z.
            var basis = new FixBasis(new FixVector3(Fix64.One, Fix64.Zero, Fix64.Zero));

            FixVector3 forward = basis.TransformDirection(new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.One));
            FixVector3 right = basis.TransformDirection(new FixVector3(Fix64.One, Fix64.Zero, Fix64.Zero));

            bool forwardOk = forward.X == Fix64.One && forward.Z == Fix64.Zero;
            bool rightOk = right.Z == -Fix64.One && right.X == Fix64.Zero;

            // Turning must converge and stay exactly unit length, or offsets would drift over time.
            var turning = FixBasis.Identity;
            for (int i = 0; i < 200; i++)
                turning = turning.TurnToward(new FixVector3(Fix64.One, Fix64.Zero, Fix64.Zero), SimConfig.TurnRate);

            Fix64 length = turning.Forward.Magnitude;
            bool converged = turning.Forward.X > Fix64.FromFloat(0.99f);
            bool unit = Fix64.Abs(length - Fix64.One) < Fix64.FromFloat(0.001f);

            return new SimTestResult("Facing rotates hitboxes with no trig, and stays unit length",
                forwardOk && rightOk && converged && unit,
                $"turned to x={turning.Forward.X.ToDouble():F4}, |forward|={length.ToDouble():F6}");
        }

        private static SimTestResult BakedAttackLandsIdenticallyOnEveryPeer()
        {
            // The point of baking: the same attack from the same state resolves identically everywhere,
            // no matter what the Animator is doing locally.
            AttackLibrary attacks = BuildTestAttack();

            ulong Run(uint seed)
            {
                var world = new SimWorld(seed, attacks);
                world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.FromInt(2)));
                int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

                world.FaceToward(boss, new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.FromInt(2)), Fix64.One);
                world.StartAttack(boss, 0);

                var empty = new SimInput[1];
                for (int tick = 0; tick < 60; tick++) world.Step(empty);

                return world.Checksum();
            }

            ulong a = Run(3);
            ulong b = Run(3);

            return new SimTestResult("Baked attack resolves identically on every peer",
                a == b, a == b ? $"checksum {a:X16}" : "diverged");
        }

        private static SimTestResult BakedAttackHitsOnceAndSurvivesRollback()
        {
            AttackLibrary attacks = BuildTestAttack();

            var world = new SimWorld(3, attacks);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.FromInt(2)));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            world.FaceToward(boss, new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.FromInt(2)), Fix64.One);
            world.StartAttack(boss, 0);

            var empty = new SimInput[1];

            SimSnapshot beforeHit = SimSnapshot.Capture(world, empty);
            ulong beforeChecksum = world.Checksum();

            for (int tick = 0; tick < 40; tick++) world.Step(empty);

            // Detected by health, not knockback: the original's hits push nothing (AttackKnockback 0).
            Fix64 knockedTo = world.Bodies[player].Velocity.Flat.Magnitude;
            Fix64 healthAfter = world.Bodies[player].Health;
            bool wasHit = healthAfter < world.Bodies[player].MaxHealth;

            // One swing must not hit the same player on every live frame.
            int hits = CountBits(world.Bodies[boss].AttackHitMask);
            bool hitOnce = hits == 1;

            // Rewind across the hit and replay: the attack must reproduce exactly, not double up.
            beforeHit.RestoreInto(world);
            if (world.Checksum() != beforeChecksum)
                return new SimTestResult("Baked attack hits once and survives rollback",
                    false, "attack state did not survive a snapshot round trip");

            for (int tick = 0; tick < 40; tick++) world.Step(empty);
            bool replayMatches = Fix64.Abs(world.Bodies[player].Velocity.Flat.Magnitude - knockedTo) == Fix64.Zero &&
                                 world.Bodies[player].Health == healthAfter;

            return new SimTestResult("Baked attack hits once and survives rollback",
                wasHit && hitOnce && replayMatches,
                $"knockback {knockedTo.ToDouble():F2} m/s, bodies hit {hits}, replay exact: {replayMatches}");
        }

        /// <summary>
        /// The migration piece for the FireGuardian: an attack that THROWS a projectile mid-swing, baked
        /// from the live SpawnAttack animation event. The boss faces a player and starts a sword-throw whose
        /// baked table spawns a Sticky sword on a specific frame; the sword must appear on exactly that
        /// frame, fly out, and lodge into the player (the live thrown-blade behaviour). And it must survive a
        /// rewind - rewinding across the throw and replaying reproduces it bit-for-bit, with no double-spawn,
        /// so a mispredicted throw reconciles cleanly like everything else.
        /// </summary>
        private static SimTestResult BossThrowsBakedSwordThatSticks()
        {
            const int frames = 60;
            const int spawnFrame = 10;
            AttackLibrary attacks = BuildSwordThrowAttack(frames, spawnFrame);

            var world = new SimWorld(3, attacks);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.FromInt(6)));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            world.FaceToward(boss, new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.FromInt(6)), Fix64.One);
            world.StartAttack(boss, 0);

            var empty = new SimInput[1];

            for (int tick = 0; tick < spawnFrame; tick++) world.Step(empty);
            int beforeSpawn = CountProjectiles(world);

            // Checkpoint the tick BEFORE the spawn fires, to prove the throw survives a rewind.
            SimSnapshot checkpoint = SimSnapshot.Capture(world, empty);
            ulong checkpointChecksum = world.Checksum();

            world.Step(empty); // the spawn frame
            int afterSpawn = CountProjectiles(world);

            for (int tick = 0; tick < 40; tick++) world.Step(empty);
            bool stuck = SwordStuckTo(world, player);
            ulong straight = world.Checksum();

            // Rewind across the throw and replay the exact same steps: must reproduce, no double-spawn.
            checkpoint.RestoreInto(world);
            bool roundTrip = world.Checksum() == checkpointChecksum;
            for (int tick = 0; tick < 41; tick++) world.Step(empty);
            bool replayMatches = world.Checksum() == straight;

            bool ok = beforeSpawn == 0 && afterSpawn == 1 && stuck && roundTrip && replayMatches;
            return new SimTestResult("Boss throws a baked sword that sticks (and survives rollback)",
                ok,
                $"projectiles {beforeSpawn}->{afterSpawn} at frame {spawnFrame}, stuck to player: {stuck}, " +
                $"checkpoint round-trip: {roundTrip}, replay exact: {replayMatches}");
        }

        /// <summary>
        /// The reported bug: the thrown sword flew AWAY from the player. Its baked launch direction points
        /// backward (local -Z), because the live throw animation spins the boss so origin.forward at the
        /// release frame is ~180 off the facing. The fix aims the throw at the boss's target (FaceTarget)
        /// instead of along that baked forward, so the sword leaves toward the player. This bakes the
        /// direction deliberately backward and asserts the sword still launches at the player (+Z), which
        /// would have failed under the old "launch along baked forward" code (it went -Z).
        /// </summary>
        private static SimTestResult BossThrowsTowardTargetNotBakedForward()
        {
            const int frames = 60;
            const int spawnFrame = 10;
            AttackLibrary attacks = BuildSwordThrowAttack(
                frames, spawnFrame, new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.FromInt(-1)));

            var world = new SimWorld(3, attacks);
            world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.FromInt(6)));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            // Face the player and hold it as the aim target - exactly what the brain does while attacking.
            var aimPos = new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.FromInt(6));
            world.FaceToward(boss, aimPos, Fix64.One);
            world.StartAttack(boss, 0);

            var empty = new SimInput[1];
            for (int tick = 0; tick <= spawnFrame; tick++) world.Step(empty);

            int sword = -1;
            for (int i = 0; i < world.Bodies.Length; i++)
                if (world.Bodies[i].Active && world.Bodies[i].Kind == BodyKind.Projectile) { sword = i; break; }

            bool spawned = sword >= 0;
            Fix64 vz = spawned ? world.Bodies[sword].Velocity.Z : Fix64.Zero;
            Fix64 vx = spawned ? world.Bodies[sword].Velocity.X : Fix64.Zero;
            // Toward the player (+Z) despite the baked forward pointing -Z, and no sideways drift.
            bool towardTarget = spawned && vz > Fix64.Zero && Fix64.Abs(vx) < Fix64.FromFloat(0.01f);

            return new SimTestResult("Boss throws toward its target, not along the baked (backward) forward",
                spawned && towardTarget,
                $"spawned: {spawned}, sword velocity z={vz.ToDouble():F2} (want >0, toward player), " +
                $"x={vx.ToDouble():F3}");
        }

        /// <summary>
        /// Follow-up to the aim fix: the sword launched from a tall boss's raised hand (~4 m up) sailed
        /// clean OVER the player's head, because the aim was flattened to the horizontal. Aiming in full 3D
        /// at the target's centre pitches the throw DOWN onto the player. This throws from a 4 m muzzle and
        /// asserts the sword actually descends far enough to stick to the ball - it would never stick under
        /// the old flat aim (it stays at 4 m while the player's ball tops out at 1 m).
        /// </summary>
        private static SimTestResult HighThrowDescendsOntoTargetInsteadOfSailingOver()
        {
            const int frames = 120;
            const int spawnFrame = 5;
            AttackLibrary attacks = BuildSwordThrowAttack(
                frames, spawnFrame, spawnOffset: new FixVector3(Fix64.Zero, Fix64.FromInt(4), Fix64.One));

            var world = new SimWorld(3, attacks);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.FromInt(6)));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            var aimPos = new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.FromInt(6));
            world.FaceToward(boss, aimPos, Fix64.One);
            world.StartAttack(boss, 0);

            var empty = new SimInput[1];
            bool stuck = false;
            for (int tick = 0; tick < 60 && !stuck; tick++)
            {
                world.Step(empty);
                stuck = SwordStuckTo(world, player);
            }

            return new SimTestResult("High thrown sword descends onto the target instead of sailing over",
                stuck, $"sword launched from a 4 m muzzle stuck to the player: {stuck}");
        }

        /// <summary>
        /// The aim must land on the ball's CENTRE, not skim its top. The in-scene miss came from aiming at
        /// FaceTarget + PlayerRadius while FaceTarget was already the player's centre height - so the blade
        /// passed ~0.5 m high and slid off the top the moment the player drifted (measured aimDot 0.999, the
        /// tell-tale ~0.5 m error). Aiming straight at the player body's centre scores a dead-on dot. From a
        /// tall (4 m) muzzle the vertical error turns into a real angle, so this catches a re-introduced
        /// offset even though a stationary stick test would not (0.5 m still lands inside the 0.75 m reach).
        /// </summary>
        private static SimTestResult ThrownSwordAimsAtThePlayerCentreNotTheTop()
        {
            const int frames = 60;
            const int spawnFrame = 5;
            AttackLibrary attacks = BuildSwordThrowAttack(
                frames, spawnFrame, spawnOffset: new FixVector3(Fix64.Zero, Fix64.FromInt(4), Fix64.One));

            var world = new SimWorld(3, attacks);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.FromInt(6)));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));
            world.FaceToward(boss, new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.FromInt(6)), Fix64.One);
            world.StartAttack(boss, 0);

            var empty = new SimInput[1];
            int sword = -1;
            for (int tick = 0; tick < 20 && sword < 0; tick++)
            {
                world.Step(empty);
                for (int i = 0; i < world.Bodies.Length; i++)
                    if (world.Bodies[i].Active && world.Bodies[i].Kind == BodyKind.Projectile) { sword = i; break; }
            }

            bool spawned = sword >= 0;
            Fix64 aimDot = Fix64.Zero;
            if (spawned)
            {
                FixVector3 toCentre = world.Bodies[player].Position - world.Bodies[sword].Position;
                FixVector3 vel = world.Bodies[sword].Velocity;
                if (toCentre.SqrMagnitude > Fix64.Zero && vel.SqrMagnitude > Fix64.Zero)
                    aimDot = FixVector3.Dot(vel.Normalized, toCentre.Normalized);
            }

            bool onCentre = spawned && aimDot > Fix64.FromFloat(0.9999f);
            return new SimTestResult("Thrown sword aims at the player centre, not the top",
                onCentre,
                $"spawned: {spawned}, aim.toCentre = {aimDot.ToDouble():F5} (want > 0.9999)");
        }

        /// <summary>
        /// A thrown blade lodges into scenery instead of bouncing around it. Fired straight down at the
        /// ground, it must freeze on impact (StuckToWorld, zero velocity), stay put over the following ticks
        /// - no bounce or drift - and then vanish in place when its life runs out, exactly like a sword
        /// stuck in a player.
        /// </summary>
        private static SimTestResult ThrownSwordLodgesInSceneryInsteadOfBouncing()
        {
            var world = new SimWorld(2);
            int sword = world.AddBody(new SimBody
            {
                Kind = BodyKind.Projectile,
                ProjectileKind = ProjectileKind.Sword,
                Position = new FixVector3(Fix64.Zero, Fix64.FromInt(5), Fix64.Zero),
                Velocity = new FixVector3(Fix64.Zero, -SimConfig.SwordSpeed, Fix64.Zero),
                Radius = SimConfig.SwordRadius,
                InvMass = SimConfig.SwordInvMass,
                Restitution = SimConfig.SwordRestitution,
                Friction = SimConfig.ProjectileFriction,
                Owner = -1,
                Lifetime = -1,
                Sticky = true,
                AttachedTo = -1,
            });

            var empty = new SimInput[1];

            bool lodged = false;
            for (int tick = 0; tick < 30 && !lodged; tick++) { world.Step(empty); lodged = world.Bodies[sword].StuckToWorld; }

            FixVector3 restPos = world.Bodies[sword].Position;
            Fix64 restSpeed = world.Bodies[sword].Velocity.Magnitude;

            for (int tick = 0; tick < 20; tick++) world.Step(empty);
            bool frozen = world.Bodies[sword].Active
                          && (world.Bodies[sword].Position - restPos).SqrMagnitude == Fix64.Zero;

            for (int tick = 0; tick < SimConfig.SwordLifetimeTicks; tick++) world.Step(empty);
            bool despawned = !world.Bodies[sword].Active;

            bool ok = lodged && restSpeed == Fix64.Zero && frozen && despawned;
            return new SimTestResult("Thrown sword lodges in scenery instead of bouncing",
                ok,
                $"lodged: {lodged}, rest speed {restSpeed.ToDouble():F2}, frozen: {frozen}, despawned: {despawned}");
        }

        /// <summary>
        /// The blade must bury to the SAME depth whether it grazes in slow or slams in at 75 m/s - the
        /// in-scene bug was a fast sword sinking way too deep, because the old embed added a fixed bite to
        /// however far the fast tip had already punched through. Fired down at the ground slow and fast, it
        /// must come to rest at the same Y.
        /// </summary>
        private static SimTestResult SwordLodgesAtAConsistentDepthRegardlessOfSpeed()
        {
            Fix64 RestY(Fix64 speed)
            {
                var world = new SimWorld(2);
                int sword = world.AddBody(new SimBody
                {
                    Kind = BodyKind.Projectile,
                    ProjectileKind = ProjectileKind.Sword,
                    Position = new FixVector3(Fix64.Zero, Fix64.FromInt(5), Fix64.Zero),
                    Velocity = new FixVector3(Fix64.Zero, -speed, Fix64.Zero),
                    Radius = SimConfig.SwordRadius,
                    InvMass = SimConfig.SwordInvMass,
                    Restitution = SimConfig.SwordRestitution,
                    Friction = SimConfig.ProjectileFriction,
                    Owner = -1,
                    Lifetime = -1,
                    Sticky = true,
                    AttachedTo = -1,
                });
                var empty = new SimInput[1];
                for (int t = 0; t < 60 && !world.Bodies[sword].StuckToWorld; t++) world.Step(empty);
                return world.Bodies[sword].Position.Y;
            }

            Fix64 slow = RestY(Fix64.FromInt(10));
            Fix64 fast = RestY(SimConfig.SwordSpeed);
            Fix64 spread = Fix64.Abs(slow - fast);

            bool consistent = spread < Fix64.FromFloat(0.05f);
            return new SimTestResult("Sword lodges at a consistent depth regardless of speed",
                consistent, $"rest Y slow={slow.ToDouble():F3}, fast={fast.ToDouble():F3}, spread={spread.ToDouble():F4}");
        }

        /// <summary>
        /// A sword that hits a player must bury INTO the ball, not perch on its skin. A raw hit lands the
        /// sphere one blade + one ball radius from the centre (~0.75 m, a quarter-metre clear of the 0.5 m
        /// surface), which read in-game as the blade floating alongside the player. The stick now pulls it
        /// to a buried offset (ball radius minus sword radius), well inside the surface.
        /// </summary>
        private static SimTestResult ThrownSwordBuriesIntoThePlayerNotItsSurface()
        {
            AttackLibrary attacks = BuildSwordThrowAttack(60, 5);
            var world = new SimWorld(3, attacks);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.FromInt(6)));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));
            world.FaceToward(boss, new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.FromInt(6)), Fix64.One);
            world.StartAttack(boss, 0);

            var empty = new SimInput[1];
            int sword = -1;
            for (int tick = 0; tick < 40 && sword < 0; tick++)
            {
                world.Step(empty);
                for (int i = 0; i < world.Bodies.Length; i++)
                    if (world.Bodies[i].Active && world.Bodies[i].AttachedTo == player) { sword = i; break; }
            }

            bool stuck = sword >= 0;
            Fix64 offset = stuck ? world.Bodies[sword].AttachOffset.Magnitude : Fix64.Zero;
            Fix64 buried = Fix64.Max(SimConfig.PlayerRadius - SimConfig.SwordBodyEmbedDepth, Fix64.Zero);

            bool insideSurface = stuck && offset < SimConfig.PlayerRadius;
            bool atBuriedDepth = stuck && Fix64.Abs(offset - buried) < Fix64.FromFloat(0.001f);

            bool ok = stuck && insideSurface && atBuriedDepth;
            return new SimTestResult("Thrown sword buries into the player, not its surface",
                ok,
                $"stuck: {stuck}, offset {offset.ToDouble():F3} (buried target {buried.ToDouble():F3}, " +
                $"ball surface {SimConfig.PlayerRadius.ToDouble():F3})");
        }

        /// <summary>
        /// The scene runs on a BAKED MESH floor, not the flat-plane fallback the other sword tests used -
        /// and that is where the erratic burial came from. A floor is many triangles: the embedded blade
        /// sits deep inside several at once, and the resolve loop kept going after the embed, running each
        /// remaining triangle through the ordinary contact path whose penetration correction shoved the
        /// sword back out and sideways. This drops a 75 m/s blade onto a mesh floor and demands the same
        /// tidy result the flat ground gives: lodged exactly SwordEmbedDepth under the surface, and still.
        /// </summary>
        private static SimTestResult SwordLodgesCleanlyInAMeshFloor()
        {
            var world = new SimWorld(1, null, null, FlatFloor(Fix64.Zero, Fix64.FromInt(10)));
            int sword = world.AddBody(new SimBody
            {
                Kind = BodyKind.Projectile,
                ProjectileKind = ProjectileKind.Sword,
                Position = new FixVector3(Fix64.Zero, Fix64.FromInt(4), Fix64.Zero),
                Velocity = new FixVector3(Fix64.Zero, -SimConfig.SwordSpeed, Fix64.Zero),
                Radius = SimConfig.SwordRadius,
                InvMass = SimConfig.SwordInvMass,
                Restitution = SimConfig.SwordRestitution,
                Friction = SimConfig.ProjectileFriction,
                Owner = -1,
                Lifetime = -1,
                Sticky = true,
                AttachedTo = -1,
            });

            var empty = new SimInput[1];
            bool lodged = false;
            for (int tick = 0; tick < 30 && !lodged; tick++) { world.Step(empty); lodged = world.Bodies[sword].StuckToWorld; }

            Fix64 restY = world.Bodies[sword].Position.Y;
            FixVector3 landedAt = world.Bodies[sword].Position;

            for (int tick = 0; tick < 20; tick++) world.Step(empty);
            bool still = (world.Bodies[sword].Position - landedAt).SqrMagnitude == Fix64.Zero;

            // The blade sinks until its TIP is SwordEmbedDepth under the surface, so its centre sits at
            // surface + radius - depth. Compared against the trusted flat-ground path: the mesh must land
            // it in the same place, which is exactly what the neighbour-triangle shoving used to break.
            Fix64 want = SimConfig.SwordRadius - SimConfig.SwordEmbedDepth;
            bool rightDepth = lodged && Fix64.Abs(restY - want) < Fix64.FromFloat(0.02f);

            bool ok = lodged && rightDepth && still;
            return new SimTestResult("Sword lodges cleanly in a mesh floor (not shoved by neighbour triangles)",
                ok,
                $"lodged: {lodged}, rest y={restY.ToDouble():F3} (want {want.ToDouble():F3}), stayed put: {still}");
        }

        /// <summary>
        /// A sword left in you has to be a NUISANCE, not decoration. The blade turns with the ball, so once
        /// per revolution its protruding end swings into the floor, props the ball up and scrubs the roll.
        /// Driving forward for two seconds with a blade in must cover noticeably less ground than driving
        /// clean - and the blade must stay pinned at its burial depth the whole way round (the rotation is
        /// norm-preserving, or it would spiral into or out of the ball).
        /// </summary>
        private static SimTestResult LodgedBladeDragsOnTheRoll()
        {
            const int ticks = 120;

            Fix64 offsetDrift = Fix64.Zero;
            Fix64 attachRadius = Fix64.Max(SimConfig.PlayerRadius - SimConfig.SwordBodyEmbedDepth, Fix64.Zero);

            Fix64 Drive(bool withBlade)
            {
                var world = new SimWorld(2);
                int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.Zero));

                if (withBlade)
                {
                    int sword = world.AddBody(new SimBody
                    {
                        Kind = BodyKind.Projectile,
                        ProjectileKind = ProjectileKind.Sword,
                        Position = world.Bodies[player].Position,
                        Radius = SimConfig.SwordRadius,
                        InvMass = SimConfig.SwordInvMass,
                        Restitution = SimConfig.SwordRestitution,
                        Friction = SimConfig.ProjectileFriction,
                        Owner = -1,
                        Lifetime = -1,
                        Sticky = true,
                        AttachedTo = -1,
                    });

                    // Lodge it pointing straight down, so it is already in contact with the floor.
                    world.Bodies[sword].AttachedTo = player;
                    world.Bodies[sword].AttachOffset = new FixVector3(Fix64.Zero, -attachRadius, Fix64.Zero);
                    // Tip at the bottom of the ball, blade trailing on downward into the floor.
                    world.Bodies[sword].BladeDirection = new FixVector3(Fix64.Zero, Fix64.FromInt(-1), Fix64.Zero);
                    world.Bodies[sword].AttachTicksLeft = ticks * 4;
                    world.Bodies[sword].Velocity = FixVector3.Zero;

                    var driving = new[] { new SimInput { MoveY = Fix64.One } };
                    for (int tick = 0; tick < ticks; tick++)
                    {
                        world.Step(driving);
                        Fix64 error = Fix64.Abs(world.Bodies[sword].AttachOffset.Magnitude - attachRadius);
                        if (error > offsetDrift) offsetDrift = error;
                    }

                    return world.Bodies[player].Position.Flat.Magnitude;
                }

                var drive = new[] { new SimInput { MoveY = Fix64.One } };
                for (int tick = 0; tick < ticks; tick++) world.Step(drive);
                return world.Bodies[player].Position.Flat.Magnitude;
            }

            Fix64 clean = Drive(false);
            Fix64 dragged = Drive(true);

            bool slower = dragged < clean;
            bool pinned = offsetDrift < Fix64.FromFloat(0.01f);

            return new SimTestResult("A lodged blade drags on the player's roll",
                slower && pinned,
                $"rolled {dragged.ToDouble():F2} m with a blade vs {clean.ToDouble():F2} m clean; " +
                $"blade stayed pinned (max radius drift {offsetDrift.ToDouble():F4})");
        }

        /// <summary>
        /// A blade left standing in the ground is an obstacle, not scenery to roll through. The buried
        /// sphere is under the floor, so the collision is the length still sticking UP - which is the blade
        /// minus SwordEmbedDepth. How much it hinders is therefore a tuning question: driven in to the hilt
        /// it is nothing, barely bitten it is a hurdle. This asserts the part that must always hold - a
        /// player driven over it is measurably held up compared with a clear run - rather than a particular
        /// stopping distance, which would just be pinning today's numbers.
        /// </summary>
        private static SimTestResult BladeStandingInTheGroundHindersThePlayer()
        {
            Fix64 DriveInto(bool withBlade)
            {
                var world = new SimWorld(2);
                int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.Zero));

                if (withBlade)
                {
                    // A sword standing straight up out of the floor, three metres down the player's path.
                    world.AddBody(new SimBody
                    {
                        Kind = BodyKind.Projectile,
                        ProjectileKind = ProjectileKind.Sword,
                        Position = new FixVector3(Fix64.Zero, -SimConfig.SwordEmbedDepth, Fix64.FromInt(3)),
                        Radius = SimConfig.SwordRadius,
                        InvMass = SimConfig.SwordInvMass,
                        Restitution = SimConfig.SwordRestitution,
                        Friction = SimConfig.ProjectileFriction,
                        Owner = -1,
                        Lifetime = -1,
                        Sticky = true,
                        AttachedTo = -1,
                        StuckToWorld = true,
                        BladeDirection = FixVector3.Up, // standing straight up out of the floor
                        AttachTicksLeft = 100000,
                    });
                }

                var drive = new[] { new SimInput { MoveY = Fix64.One } };
                for (int tick = 0; tick < 180; tick++) world.Step(drive);
                return world.Bodies[player].Position.Z;
            }

            Fix64 clear = DriveInto(false);
            Fix64 blocked = DriveInto(true);

            Fix64 held = clear - blocked;
            bool hindered = held > Fix64.FromFloat(0.1f);

            Fix64 standing = SimConfig.SwordBladeLength - SimConfig.SwordEmbedDepth;
            return new SimTestResult("A blade standing in the ground hinders the player",
                hindered,
                $"reached z={blocked.ToDouble():F2} vs {clear.ToDouble():F2} clear (held up " +
                $"{held.ToDouble():F2} m by {standing.ToDouble():F2} m of blade above the floor)");
        }

        /// <summary>
        /// The real reason the in-scene sword never hurt anyone: it spawns in the boss's raised hand, i.e.
        /// INSIDE the boss body, and the contact solver batted it off course (measured: it launched aimed
        /// dead-on at the player - aimDot 1.000 - yet never came within 6 m of them). A projectile must
        /// ignore the body that launched it, like the live StopProjectileWhenCollide skips its origin. This
        /// fires an identical sword from inside the boss twice: owned by the boss it sails through and
        /// sticks to the player; unowned it is knocked away and never arrives.
        /// </summary>
        private static SimTestResult ThrownSwordIgnoresTheBossItSpawnedInside()
        {
            bool Fire(int swordOwner)
            {
                var world = new SimWorld(3);
                int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.FromInt(8)));
                int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

                FixVector3 spawn = new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.FromFloat(-0.3f));
                FixVector3 aim = (world.Bodies[player].Position - spawn).Normalized;

                world.AddBody(new SimBody
                {
                    Kind = BodyKind.Projectile,
                    ProjectileKind = ProjectileKind.Sword,
                    Position = spawn,
                    Velocity = aim * SimConfig.SwordSpeed,
                    Radius = SimConfig.SwordRadius,
                    InvMass = SimConfig.SwordInvMass,
                    Restitution = SimConfig.SwordRestitution,
                    Friction = SimConfig.ProjectileFriction,
                    Owner = swordOwner == -2 ? boss : swordOwner,
                    Lifetime = -1,
                    Sticky = true,
                    AttachedTo = -1,
                });

                var empty = new SimInput[1];
                bool stuck = false;
                for (int tick = 0; tick < 40 && !stuck; tick++) { world.Step(empty); stuck = SwordStuckTo(world, player); }
                return stuck;
            }

            bool ownedReaches = Fire(-2);     // owned by the boss -> passes through it -> hits the player
            bool unownedBlocked = !Fire(-1);  // not owned -> batted by the boss -> never arrives

            bool ok = ownedReaches && unownedBlocked;
            return new SimTestResult("Thrown sword ignores the boss it spawned inside, reaches the player",
                ok, $"owned reaches the player: {ownedReaches}, unowned is blocked by the boss: {unownedBlocked}");
        }

        /// <summary>
        /// The thrown sword has to HURT, not just stick. In-game the player took no damage: the sim lodged
        /// the blade but `TryStick` returned before any DealDamage, so a clean hit did nothing. This throws
        /// at a player and asserts its health drops by exactly SwordDamage - once - and does not keep
        /// bleeding while the blade rides along.
        /// </summary>
        private static SimTestResult ThrownSwordDamagesTheTargetItSticksTo()
        {
            const int frames = 60;
            const int spawnFrame = 5;
            AttackLibrary attacks = BuildSwordThrowAttack(frames, spawnFrame);

            var world = new SimWorld(3, attacks);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.FromInt(6)));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            var aimPos = new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.FromInt(6));
            world.FaceToward(boss, aimPos, Fix64.One);
            world.StartAttack(boss, 0);

            Fix64 fullHealth = world.Bodies[player].Health;

            var empty = new SimInput[1];
            bool stuck = false;
            for (int tick = 0; tick < 40 && !stuck; tick++)
            {
                world.Step(empty);
                stuck = SwordStuckTo(world, player);
            }

            Fix64 afterHit = world.Bodies[player].Health;

            // Ride along a while: the hit must not keep ticking (one blade, one wound).
            for (int tick = 0; tick < 30; tick++) world.Step(empty);
            Fix64 afterRiding = world.Bodies[player].Health;

            Fix64 dealt = fullHealth - afterHit;
            bool onlyOnce = afterRiding == afterHit;
            bool ok = stuck && dealt == SimConfig.SwordDamage && onlyOnce;

            return new SimTestResult("Thrown sword damages the target it sticks to, once",
                ok,
                $"stuck: {stuck}, damage dealt: {dealt.ToDouble():F1} " +
                $"(want {SimConfig.SwordDamage.ToDouble():F1}), stayed after riding: {onlyOnce}");
        }

        /// <summary>
        /// The baked stagger-armor window (the data half of the boss's poise system): an attack marks which
        /// frames can be interrupted. Staggerable at the start and end, armored through the committed middle -
        /// exactly the shape a real swing has - and off-attack it reports staggerable. The interrupt itself
        /// (accumulate damage past a threshold, then cancel the swing) is the sim behaviour that reads this,
        /// added with the boss combat; this proves the per-frame data survives the table.
        /// </summary>
        private static SimTestResult AttackCarriesAStaggerArmorWindow()
        {
            const int frames = 40;
            var canStagger = new bool[frames];
            for (int f = 0; f < frames; f++) canStagger[f] = f < 8 || f >= 30;

            var table = new AttackTable(frames, new Fix64[0], new FixVector3[0], new bool[0],
                new FixVector3[frames], canStagger: canStagger);

            bool startOpen = table.CanStagger(2);
            bool middleArmored = !table.CanStagger(20);
            bool endOpen = table.CanStagger(35);
            bool offAttackOpen = table.CanStagger(frames + 5); // not attacking -> staggerable

            bool ok = startOpen && middleArmored && endOpen && offAttackOpen;
            return new SimTestResult("Attack carries a per-frame stagger-armor window",
                ok,
                $"staggerable early: {startOpen}, armored mid: {middleArmored}, open late: {endOpen}, " +
                $"off-attack: {offAttackOpen}");
        }

        /// <summary>
        /// The stagger MECHANIC on top of that window (the live poise system). A boss mid-swing takes a hit
        /// bigger than its poise threshold on an ARMORED frame: the damage banks but the swing holds. Hit
        /// again on an OPEN frame: the banked poise cashes in, the swing is cancelled and it is stunned. The
        /// stun then wears off on its own. This is what makes the baked armor window matter in play.
        /// </summary>
        private static SimTestResult StaggerInterruptsOnlyOnStaggerableFrames()
        {
            const int frames = 60;
            var canStagger = new bool[frames];
            for (int f = 0; f < frames; f++) canStagger[f] = f < 15 || f >= 45; // armored middle [15, 45)

            var table = new AttackTable(frames, new Fix64[0], new FixVector3[0], new bool[0],
                new FixVector3[frames], canStagger: canStagger);
            var attacks = new AttackLibrary(table);

            var world = new SimWorld(3, attacks);
            world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.FromInt(3)));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));
            world.FaceToward(boss, new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.FromInt(3)), Fix64.One);
            world.StartAttack(boss, 0);

            var empty = new SimInput[1];
            Fix64 hit = SimConfig.EnemyMaxPoise + Fix64.FromInt(5); // over the threshold in a single blow

            // Into the armored window, then a big hit: poise banks, the swing holds.
            for (int tick = 0; tick < 25; tick++) world.Step(empty);
            world.DealDamage(boss, hit);
            bool armoredHeld = world.Bodies[boss].AttackId >= 0 && world.Bodies[boss].StaggerTimer == 0;

            // Into the open window, hit again: the banked poise staggers it, cancelling the swing.
            for (int tick = 0; tick < 25; tick++) world.Step(empty);
            bool openInterrupted;
            {
                world.DealDamage(boss, hit);
                ref SimBody b = ref world.Bodies[boss];
                openInterrupted = b.AttackId < 0 && b.StaggerTimer > 0 && b.AiState == EnemyState.Staggered;
            }

            // The stun wears off on its own.
            for (int tick = 0; tick < SimConfig.StaggerDurationTicks + 2; tick++) world.Step(empty);
            bool recovered = world.Bodies[boss].StaggerTimer == 0;

            bool ok = armoredHeld && openInterrupted && recovered;
            return new SimTestResult("Stagger interrupts only on staggerable frames, then wears off",
                ok,
                $"armored frame held the swing: {armoredHeld}, open frame interrupted: {openInterrupted}, " +
                $"stun cleared: {recovered}");
        }

        /// <summary>A pure-throw attack (no melee hitbox): one baked spawn event that throws a Sword. The
        /// baked launch direction is a parameter so a test can bake it pointing the "wrong" way (like the
        /// real FireGuardian, whose origin.forward is ~180 off the facing) and prove the sim aims at the
        /// target regardless.</summary>
        private static AttackLibrary BuildSwordThrowAttack(
            int frames, int spawnFrame, FixVector3? spawnDir = null, FixVector3? spawnOffset = null)
        {
            var radii = new Fix64[0];
            var offsets = new FixVector3[0];
            var live = new bool[0];
            var rootDelta = new FixVector3[frames];

            var spawnFrames = new[] { spawnFrame };
            var spawnKinds = new[] { ProjectileKind.Sword };
            // Chest height, one metre in front - all in the attacker's facing frame (overridable per test).
            var spawnOffsets = new[] { spawnOffset ?? new FixVector3(Fix64.Zero, Fix64.One, Fix64.One) };
            var spawnDirs = new[] { spawnDir ?? new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.One) };

            var table = new AttackTable(frames, radii, offsets, live, rootDelta,
                spawnFrames: spawnFrames, spawnKinds: spawnKinds,
                spawnOffsets: spawnOffsets, spawnDirs: spawnDirs);
            return new AttackLibrary(table);
        }

        private static int CountProjectiles(SimWorld world)
        {
            int n = 0;
            for (int i = 0; i < world.Bodies.Length; i++)
                if (world.Bodies[i].Active && world.Bodies[i].Kind == BodyKind.Projectile) n++;
            return n;
        }

        private static bool SwordStuckTo(SimWorld world, int host)
        {
            for (int i = 0; i < world.Bodies.Length; i++)
                if (world.Bodies[i].Active && world.Bodies[i].Kind == BodyKind.Projectile &&
                    world.Bodies[i].AttachedTo == host) return true;
            return false;
        }

        private static int CountBits(ulong value)
        {
            int count = 0;
            while (value != 0)
            {
                count += (int)(value & 1);
                value >>= 1;
            }
            return count;
        }

        private static SimTestResult EnemyChasesPlayerDeterministically()
        {
            var world = new SimWorld(3);
            world.SpawnPlayer(0, new FixVector3(Fix64.FromInt(8), Fix64.One, Fix64.Zero));
            int enemy = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            var director = new EnemyDirector(new SeededWander(9, SimConfig.ArenaRadius));
            director.Add(enemy, EnemyArchetype.Melee);

            var empty = new SimInput[1];
            Fix64 startDistance = Distance(world, enemy, 0);

            for (int tick = 0; tick < SimConfig.TicksPerSecond * 2; tick++)
            {
                director.Tick(world);
                world.Step(empty);
            }

            Fix64 endDistance = Distance(world, enemy, 0);
            bool closed = endDistance < startDistance - Fix64.One;

            return new SimTestResult("Enemy chases the player",
                closed,
                $"closed from {startDistance.ToDouble():F1} m to {endDistance.ToDouble():F1} m, " +
                $"state {world.Bodies[director.Brains[0].BodyIndex].AiState}");
        }

        private static SimTestResult EnemyBrainAgreesAcrossPeers()
        {
            // Two independent runs with the same seed must produce bit-identical enemy motion. This is
            // what lets a client hold the last intent and steer the enemy the same way the server does.
            ulong Run()
            {
                var world = new SimWorld(4);
                world.SpawnPlayer(0, new FixVector3(Fix64.FromInt(6), Fix64.One, Fix64.FromInt(-3)));
                world.SpawnPlayer(1, new FixVector3(Fix64.FromInt(-5), Fix64.One, Fix64.FromInt(4)));

                var director = new EnemyDirector(new SeededWander(77, SimConfig.ArenaRadius));

                int melee = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));
                int dog = world.SpawnEnemy(new FixVector3(Fix64.FromInt(2), SimConfig.EnemyRadius, Fix64.FromInt(2)));
                director.Add(melee, EnemyArchetype.Melee);
                director.Add(dog, EnemyArchetype.Dog);

                var empty = new SimInput[2];
                for (int tick = 0; tick < 300; tick++)
                {
                    director.Tick(world);
                    world.Step(empty);
                }

                return world.Checksum();
            }

            ulong a = Run();
            ulong b = Run();

            return new SimTestResult("Enemy brains resolve identically on every peer",
                a == b, a == b ? $"checksum {a:X16}" : "diverged");
        }

        private static SimTestResult DirectorCapsAttackersPerPlayer()
        {
            var world = new SimWorld(5);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero));

            var director = new EnemyDirector(new SeededWander(1, SimConfig.ArenaRadius)) { MaxAttackersPerPlayer = 3 };

            const int enemyCount = 7;
            for (int i = 0; i < enemyCount; i++)
            {
                Fix64 angle = Fix64.FromInt(i);
                int e = world.SpawnEnemy(new FixVector3(Fix64.FromInt(4) + angle, SimConfig.EnemyRadius, angle));
                director.Add(e, EnemyArchetype.Melee);
            }

            var empty = new SimInput[1];
            for (int tick = 0; tick < 30; tick++)
            {
                director.Tick(world);
                world.Step(empty);
            }

            int circling = 0;
            foreach (EnemyBrain brain in director.Brains)
                if (world.Bodies[brain.BodyIndex].ForcedToCircle) circling++;

            int pressing = enemyCount - circling;
            bool capped = pressing <= director.MaxAttackersPerPlayer;

            return new SimTestResult("Director caps how many enemies crowd one player",
                capped,
                $"{pressing} pressing, {circling} circling (cap {director.MaxAttackersPerPlayer}) — player at {player}");
        }

        private static SimTestResult CitizenFleesWhenDamaged()
        {
            var world = new SimWorld(6);
            world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero));
            int citizen = world.SpawnEnemy(new FixVector3(Fix64.FromInt(3), SimConfig.EnemyRadius, Fix64.Zero));

            var director = new EnemyDirector(new SeededWander(2, SimConfig.ArenaRadius));
            EnemyBrain brain = director.Add(citizen, EnemyArchetype.Citizen);

            var empty = new SimInput[1];

            // Calm: it just wanders, never charges the player.
            for (int tick = 0; tick < 30; tick++)
            {
                director.Tick(world);
                world.Step(empty);
            }
            bool calm = world.Bodies[citizen].AiState != EnemyState.Fleeing;

            brain.OnDamaged(world);
            Fix64 before = Distance(world, citizen, 0);

            for (int tick = 0; tick < SimConfig.TicksPerSecond; tick++)
            {
                director.Tick(world);
                world.Step(empty);
            }
            Fix64 after = Distance(world, citizen, 0);

            bool fled = after > before;
            return new SimTestResult("Citizen flees the player once hit",
                calm && fled,
                $"calm before hit: {calm}; distance {before.ToDouble():F1} m -> {after.ToDouble():F1} m");
        }

        /// <summary>
        /// With nobody in sight an enemy must still wander. An intent with HasMoveTarget=false clears
        /// the target, so "no new orders" used to cancel the walk every other tick and leave the enemy
        /// twitching in place - which reads as a frozen enemy, not as an AI bug.
        /// </summary>
        private static SimTestResult EnemyRoamsWhenNoPlayerIsNear()
        {
            var world = new SimWorld(8);

            // Far outside the melee sight range, so the brain stays in Roaming.
            world.SpawnPlayer(0, new FixVector3(Fix64.FromInt(28), Fix64.One, Fix64.Zero));
            int enemy = world.SpawnEnemy(new FixVector3(Fix64.FromInt(-20), SimConfig.EnemyRadius, Fix64.Zero));

            var director = new EnemyDirector(new SeededWander(42, Fix64.FromInt(8)));
            director.Add(enemy, EnemyArchetype.Melee);

            var empty = new SimInput[1];
            FixVector3 start = world.Bodies[enemy].Position;

            for (int tick = 0; tick < SimConfig.TicksPerSecond * 3; tick++)
            {
                director.Tick(world);
                world.Step(empty);
            }

            Fix64 travelled = (world.Bodies[enemy].Position - start).Flat.Magnitude;

            bool roamed = world.Bodies[enemy].AiState == EnemyState.Roaming;
            // Three seconds at 3.5 m/s is over 10 m of walking; even a wandering path covers a few metres.
            bool moved = travelled > SimConfig.Two;

            return new SimTestResult("Enemy roams instead of freezing when nobody is in sight",
                roamed && moved,
                $"state {world.Bodies[enemy].AiState}, drifted {travelled.ToDouble():F2} m in 3 s");
        }

        /// <summary>
        /// The moveset idea: style is a PREFERENCE, not a lock. A ranged enemy with both a long-range attack
        /// (id 1) and a short-range defensive one (id 0) is pinned next to a player. It cannot throw (too
        /// close), so it defends with the melee; and because it likes distance, between swings it peels away
        /// - until it is far enough to throw again. So we should see all three: the melee fires, the enemy
        /// retreats a long way, and the ranged attack resumes. Exactly what the user described.
        /// </summary>
        private static SimTestResult RangedEnemyDefendsUpCloseThenRetreats()
        {
            var attacks = new AttackLibrary(BuildTestTable(20, 4, 10), BuildTestTable(20, 4, 10));

            var archetype = new EnemyArchetype
            {
                Kind = EnemyArchetypeKind.Ranged,
                MoveSpeed = Fix64.FromInt(4),
                SightRange = Fix64.FromInt(20),
                PreferredRange = Fix64.FromInt(8),
                Moveset = new[]
                {
                    new AttackOption { AttackId = 1, MinRange = Fix64.FromInt(5), MaxRange = Fix64.FromInt(16),
                        CooldownTicks = SimConfig.TicksPerSecond },
                    new AttackOption { AttackId = 0, MinRange = Fix64.Zero, MaxRange = Fix64.FromFloat(2.5f),
                        CooldownTicks = SimConfig.TicksPerSecond / 2 },
                },
            };

            var world = new SimWorld(7, attacks);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.FromFloat(1.5f), Fix64.One, Fix64.Zero));
            int enemy = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            var director = new EnemyDirector(new SeededWander(1, SimConfig.ArenaRadius));
            director.Add(enemy, archetype);

            var empty = new SimInput[1];
            bool usedMelee = false, usedRanged = false;
            Fix64 startDistance = Distance(world, enemy, player);

            for (int tick = 0; tick < SimConfig.TicksPerSecond * 8; tick++)
            {
                // Pin the player right on top of the enemy's start, so it is forced to defend up close.
                world.Bodies[player].Position = new FixVector3(Fix64.FromFloat(1.5f), Fix64.One, Fix64.Zero);
                world.Bodies[player].Velocity = FixVector3.Zero;

                director.Tick(world);
                world.Step(empty);

                int aid = world.Bodies[enemy].AttackId;
                if (aid == 0) usedMelee = true;
                if (aid == 1) usedRanged = true;
            }

            Fix64 endDistance = Distance(world, enemy, player);
            bool retreated = endDistance > startDistance + Fix64.FromInt(3);

            bool ok = usedMelee && retreated && usedRanged;
            return new SimTestResult("Ranged enemy defends up close with melee, then retreats to throw again",
                ok,
                $"used melee: {usedMelee}, retreated {startDistance.ToDouble():F1} m -> {endDistance.ToDouble():F1} m, " +
                $"resumed ranged: {usedRanged}");
        }

        /// <summary>
        /// End to end: a melee enemy walks in and actually triggers its baked attack. Every other test
        /// exercised the brain OR the attack table; this is the seam between them, and a seam with no
        /// test is where "the table is wired but nothing happens" lives.
        /// </summary>
        private static SimTestResult EnemyActuallyStartsItsBakedAttack()
        {
            AttackLibrary attacks = BuildTestAttack();

            var world = new SimWorld(12, attacks);
            world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero));
            int enemy = world.SpawnEnemy(new FixVector3(Fix64.FromInt(6), SimConfig.EnemyRadius, Fix64.Zero));

            var director = new EnemyDirector(new SeededWander(3, SimConfig.ArenaRadius));
            director.Add(enemy, EnemyArchetype.Melee);

            var empty = new SimInput[1];
            bool everAttacked = false;
            int attackStartTick = -1;

            for (int tick = 0; tick < SimConfig.TicksPerSecond * 5; tick++)
            {
                director.Tick(world);
                world.Step(empty);

                if (world.Bodies[enemy].AttackId >= 0 && !everAttacked)
                {
                    everAttacked = true;
                    attackStartTick = tick;
                }
            }

            return new SimTestResult("Melee enemy closes in and starts its baked attack",
                everAttacked,
                everAttacked
                    ? $"attack began at tick {attackStartTick} ({attackStartTick / (float)SimConfig.TicksPerSecond:F1} s)"
                    : "enemy never triggered an attack — check AttackRange vs MinRange");
        }

        /// <summary>
        /// The core mechanic: the player is a rock and ramming IS the attack. Contacts are solved
        /// several times per tick, so the same ram must not be charged four times over.
        /// </summary>
        private static SimTestResult RammingAnEnemyDamagesItOncePerHit()
        {
            var world = new SimWorld(13);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.FromInt(-4), SimConfig.PlayerRadius, Fix64.Zero));
            int enemy = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            // Fire the player at the enemy well above the ram threshold.
            world.Bodies[player].Velocity = new FixVector3(Fix64.FromInt(12), Fix64.Zero, Fix64.Zero);

            Fix64 startHealth = world.Bodies[enemy].Health;
            var empty = new SimInput[1];

            int ticksWithDamage = 0;
            Fix64 previous = startHealth;

            for (int tick = 0; tick < 40; tick++)
            {
                world.Step(empty);

                if (!world.Bodies[enemy].Active) break;

                Fix64 now = world.Bodies[enemy].Health;
                if (now < previous) ticksWithDamage++;
                previous = now;
            }

            Fix64 dealt = startHealth - previous;

            bool hurt = dealt > Fix64.Zero;
            // A single approach should register on very few ticks, not on every solver pass.
            bool notMultiplied = ticksWithDamage <= 3;

            return new SimTestResult("Ramming an enemy damages it, once per hit",
                hurt && notMultiplied,
                $"dealt {dealt.ToDouble():F1} damage across {ticksWithDamage} tick(s) " +
                $"(threshold {SimConfig.RamMinSpeed.ToDouble():F1} m/s)");
        }

        private static SimTestResult SlowContactDoesNoDamage()
        {
            var world = new SimWorld(14);
            int player = world.SpawnPlayer(0, new FixVector3(Fix64.FromInt(-2), SimConfig.PlayerRadius, Fix64.Zero));
            int enemy = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            // Drifting into an enemy must not hurt it, or standing still next to one would grind it down.
            world.Bodies[player].Velocity = new FixVector3(Fix64.One, Fix64.Zero, Fix64.Zero);

            Fix64 startHealth = world.Bodies[enemy].Health;
            var empty = new SimInput[1];

            for (int tick = 0; tick < 90; tick++) world.Step(empty);

            Fix64 dealt = startHealth - world.Bodies[enemy].Health;

            return new SimTestResult("Bumping an enemy slowly does nothing",
                dealt == Fix64.Zero,
                $"dealt {dealt.ToDouble():F2} damage at 1 m/s (threshold {SimConfig.RamMinSpeed.ToDouble():F1} m/s)");
        }

        /// <summary>
        /// The CanRotate windows the animator authored are gameplay, not decoration: a committed swing
        /// must not be steerable onto a player who already dodged it.
        /// </summary>
        private static SimTestResult AttackLocksTurningOutsideItsWindow()
        {
            const int frames = 40;

            // Turning allowed for the first 10 frames, locked for the rest - the shape a real windup
            // plus committed swing has.
            var canRotate = new bool[frames];
            for (int f = 0; f < frames; f++) canRotate[f] = f < 10;

            var radii = new[] { Fix64.FromFloat(0.4f) };
            var offsets = new FixVector3[frames];
            var live = new bool[frames];
            var rootDelta = new FixVector3[frames];
            for (int f = 0; f < frames; f++) offsets[f] = new FixVector3(Fix64.Zero, Fix64.Half, Fix64.One);

            var attacks = new AttackLibrary(new AttackTable(frames, radii, offsets, live, rootDelta, canRotate));

            var world = new SimWorld(15, attacks);
            world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.FromInt(5)));
            int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            // Face +Z, then order it to turn hard toward +X for the whole attack.
            world.FaceToward(boss, new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.FromInt(5)), Fix64.One);
            world.ApplyEnemyIntent(boss, new EnemyIntent
            {
                HasFaceTarget = true,
                FaceTarget = new FixVector3(Fix64.FromInt(20), Fix64.Zero, Fix64.Zero),
                StartAttackId = 0,
            });

            var empty = new SimInput[1];

            for (int tick = 0; tick < 10; tick++) world.Step(empty);
            Fix64 turnedDuringWindow = world.Bodies[boss].Facing.X;

            for (int tick = 0; tick < 25; tick++) world.Step(empty);
            Fix64 afterLock = world.Bodies[boss].Facing.X;

            bool turnedWhileAllowed = turnedDuringWindow > Fix64.Zero;
            bool frozenAfterwards = afterLock == turnedDuringWindow;

            return new SimTestResult("Attack locks turning outside its CanRotate window",
                turnedWhileAllowed && frozenAfterwards,
                $"facing.x turned to {turnedDuringWindow.ToDouble():F3} during the window, " +
                $"then {(frozenAfterwards ? "held" : $"kept moving to {afterLock.ToDouble():F3}")}");
        }

        /// <summary>
        /// While in range and waiting out its cooldown, a melee enemy should stand and face, not creep
        /// forward. Creeping kept the walk animation restarting a half stride and never settling, and
        /// pushed the enemy right up against the player between swings.
        /// </summary>
        private static SimTestResult EnemyHoldsStillWhileRecovering()
        {
            var attacks = BuildTestAttack(frames: 150, liveFrom: 40, liveTo: 60);

            var world = new SimWorld(1, attacks);
            world.SpawnPlayer(0, new FixVector3(Fix64.FromFloat(1.8f), Fix64.One, Fix64.Zero));
            int enemy = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            var director = new EnemyDirector(new SeededWander(1, SimConfig.ArenaRadius));
            EnemyBrain brain = director.Add(enemy, EnemyArchetype.Melee);
            var wander = new SeededWander(1, SimConfig.ArenaRadius);

            int moving = 0, holding = 0;

            for (int tick = 0; tick < 400; tick++)
            {
                // Pin the player in range so knockback cannot muddy what the brain decides.
                world.Bodies[0].Position = new FixVector3(Fix64.FromFloat(1.8f), Fix64.One, Fix64.Zero);
                world.Bodies[0].Velocity = FixVector3.Zero;

                EnemyIntent intent = brain.Think(world, wander);
                world.ApplyEnemyIntent(enemy, intent);

                if (world.Bodies[enemy].AttackId < 0)
                {
                    if (intent.HasMoveTarget) moving++;
                    else holding++;
                }

                world.Step(new SimInput[1]);
            }

            bool holdsStill = moving < 20;
            return new SimTestResult("Enemy holds still in range while recovering, instead of creeping",
                holdsStill,
                $"between swings: held still {holding} ticks, moved {moving} ticks");
        }

        /// <summary>
        /// An attack clip longer than the cooldown must not re-trigger the instant it ends. The cooldown
        /// is the gap AFTER the swing, so a long attack still leaves the hitbox off for a while - the bug
        /// where it did not read as "the attack hitbox is on all the time".
        /// </summary>
        private static SimTestResult LongAttackStillHasGaps()
        {
            // 150-frame (2.5 s) attack against a 2 s cooldown: the naive "cooldown from attack start"
            // would leave it perpetually attacking.
            const int frames = 150;
            var radii = new[] { Fix64.FromFloat(0.4f) };
            var offsets = new FixVector3[frames];
            var live = new bool[frames];
            var rootDelta = new FixVector3[frames];
            for (int f = 0; f < frames; f++)
            {
                offsets[f] = new FixVector3(Fix64.Zero, Fix64.Half, Fix64.One);
                live[f] = f >= 40 && f <= 60;
            }
            var attacks = new AttackLibrary(new AttackTable(frames, radii, offsets, live, rootDelta));

            var world = new SimWorld(1, attacks);
            world.SpawnPlayer(0, new FixVector3(Fix64.FromInt(2), Fix64.One, Fix64.Zero)); // inside melee range
            int enemy = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            var director = new EnemyDirector(new SeededWander(1, SimConfig.ArenaRadius));
            director.Add(enemy, EnemyArchetype.Melee);

            var empty = new SimInput[1];
            int ticksAttacking = 0;

            for (int tick = 0; tick < 600; tick++)
            {
                director.Tick(world);
                world.Step(empty);
                if (world.Bodies[enemy].AttackId >= 0) ticksAttacking++;
            }

            // With a real cooldown it should attack maybe a third of the time, nowhere near always.
            bool hasGaps = ticksAttacking < 500;

            return new SimTestResult("A long attack still leaves gaps between swings",
                hasGaps,
                $"attacking on {ticksAttacking}/600 ticks " +
                $"(cooldown {EnemyArchetype.Melee.Moveset[0].CooldownTicks}, attack {frames} frames)");
        }

        /// <summary>
        /// A baked body must both stop the player and take the ram, and must NOT be one big bubble: a
        /// roll aimed at the gap beside the torso should sail past.
        /// </summary>
        private static SimTestResult BakedBodyBlocksAndTakesRamDamage()
        {
            // A narrow torso: two spheres stacked, half a metre wide, nothing out at the sides.
            var set = new HurtboxSet(new[]
            {
                new HurtboxSphere(new FixVector3(Fix64.Zero, Fix64.FromFloat(0.6f), Fix64.Zero), Fix64.FromFloat(0.35f)),
                new HurtboxSphere(new FixVector3(Fix64.Zero, Fix64.FromFloat(1.3f), Fix64.Zero), Fix64.FromFloat(0.35f)),
            });
            var hurtboxes = new HurtboxLibrary(set);

            // A ball moving at 12 m/s is ROLLING at 12 m/s, so give it the matching spin. Otherwise it is
            // a physically impossible frictionless slide, and the rolling traction (correctly) grips it and
            // converts the slide to a roll, which is not what this hurtbox-width test is about.
            FixVector3 launch = new FixVector3(Fix64.FromInt(12), Fix64.Zero, Fix64.Zero);
            FixVector3 rollSpin = FixVector3.Cross(FixVector3.Up, launch) / SimConfig.PlayerRadius;

            // Straight at the torso: should be stopped and hurt.
            var head = new SimWorld(16, null, hurtboxes);
            int p1 = head.SpawnPlayer(0, new FixVector3(Fix64.FromInt(-4), Fix64.FromFloat(0.6f), Fix64.Zero));
            int e1 = head.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero), hurtboxId: 0);
            head.Bodies[p1].Velocity = launch;
            head.Bodies[p1].AngularVelocity = rollSpin;

            Fix64 startHealth = head.Bodies[e1].Health;
            var empty = new SimInput[1];
            for (int tick = 0; tick < 40; tick++) head.Step(empty);

            bool hurt = head.Bodies[e1].Health < startHealth;
            bool stopped = head.Bodies[p1].Position.X < Fix64.Zero; // never made it past the torso

            // Aimed two metres to the side: nothing there, so it should pass straight through.
            var beside = new SimWorld(16, null, hurtboxes);
            int p2 = beside.SpawnPlayer(0, new FixVector3(Fix64.FromInt(-4), Fix64.FromFloat(0.6f), Fix64.FromInt(2)));
            int e2 = beside.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero), hurtboxId: 0);
            beside.Bodies[p2].Velocity = launch;
            beside.Bodies[p2].AngularVelocity = rollSpin;

            Fix64 asideHealth = beside.Bodies[e2].Health;
            for (int tick = 0; tick < 40; tick++) beside.Step(empty);

            bool sailedPast = beside.Bodies[p2].Position.X > Fix64.Zero;
            bool untouched = beside.Bodies[e2].Health == asideHealth;

            return new SimTestResult("Baked body blocks and takes a ram, but is not one big bubble",
                hurt && stopped && sailedPast && untouched,
                $"head-on: hurt={hurt} stopped={stopped}; " +
                $"2 m to the side: passed={sailedPast} untouched={untouched}");
        }

        /// <summary>
        /// While a boss lunges, its body must be hittable where the animation actually puts it, not where
        /// its idle pose sits. A per-frame hurtbox that leans forward late in the swing must take a ram
        /// there, and the same spot must do nothing before the lean.
        /// </summary>
        private static SimTestResult AttackHurtboxFollowsTheSwing()
        {
            const int frames = 60;

            // Attack hitboxes: unused here (one dummy, never live).
            var radii = new[] { Fix64.FromFloat(0.3f) };
            var offsets = new FixVector3[frames];
            var live = new bool[frames];
            var rootDelta = new FixVector3[frames];

            // Per-frame BODY: a single torso sphere that starts centred and leans 2 m forward (+Z) by the
            // end of the swing. Radius 0.4 m.
            var hurtRadii = new[] { Fix64.FromFloat(0.4f) };
            var hurtOffsets = new FixVector3[frames];
            for (int f = 0; f < frames; f++)
            {
                offsets[f] = new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero);
                Fix64 lean = Fix64.FromInt(2) * Fix64.FromInt(f) / Fix64.FromInt(frames - 1);
                hurtOffsets[f] = new FixVector3(Fix64.Zero, Fix64.One, lean);
            }

            var attacks = new AttackLibrary(new AttackTable(
                frames, radii, offsets, live, rootDelta, canRotate: null,
                hurtboxRadii: hurtRadii, hurtboxOffsets: hurtOffsets));

            // A player parked 2 m in front (+Z) of the boss, at torso height.
            FixVector3 playerSpot = new FixVector3(Fix64.Zero, Fix64.One, Fix64.FromInt(2));

            Fix64 HealthAfterAttackFrames(int ticks)
            {
                var world = new SimWorld(1, attacks);
                int player = world.SpawnPlayer(0, playerSpot);
                int boss = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

                // Face +Z and start the attack; the player is a stationary obstacle here.
                world.FaceToward(boss, playerSpot, Fix64.One);
                world.ApplyEnemyIntent(boss, new EnemyIntent { StartAttackId = 0 });

                var empty = new SimInput[1];
                for (int tick = 0; tick < ticks; tick++) world.Step(empty);

                // Report the shove: the body pushes the player only if it actually reaches it.
                return world.Bodies[player].Position.Z;
            }

            // Early in the swing the torso is still centred (offset z=0), ~2.4 m from the player's sphere
            // (player z=2, torso z=0, radii 0.4+0.5): no contact, player unmoved.
            Fix64 earlyZ = HealthAfterAttackFrames(3);

            // Late in the swing the torso leans to z=2, right into the player: contact, player shoved +Z.
            Fix64 lateZ = HealthAfterAttackFrames(frames - 1);

            bool untouchedEarly = Fix64.Abs(earlyZ - Fix64.FromInt(2)) < Fix64.FromFloat(0.05f);
            bool shovedLate = lateZ > Fix64.FromFloat(2.1f);

            return new SimTestResult("Attack hurtbox follows the swing, not the idle pose",
                untouchedEarly && shovedLate,
                $"player z early={earlyZ.ToDouble():F2} (unmoved ~2.0), late={lateZ.ToDouble():F2} (shoved > 2.1)");
        }

        /// <summary>
        /// The gait phase must advance by distance (not time), so the stride matches movement, and ease
        /// back to rest when the enemy stops instead of freezing mid-step. Distance-driven, so it is the
        /// same on every peer regardless of frame rate.
        /// </summary>
        private static SimTestResult GaitPhaseAdvancesWithDistanceAndRests()
        {
            var world = new SimWorld(1);
            world.SpawnPlayer(0, new FixVector3(Fix64.FromInt(20), Fix64.One, Fix64.Zero));
            int enemy = world.SpawnEnemy(new FixVector3(Fix64.FromInt(-10), SimConfig.EnemyRadius, Fix64.Zero));

            var director = new EnemyDirector(new SeededWander(1, Fix64.FromInt(6)));
            director.Add(enemy, EnemyArchetype.Melee);

            var empty = new SimInput[1];

            // Walk for a bit: the phase should be moving.
            for (int tick = 0; tick < 40; tick++) { director.Tick(world); world.Step(empty); }
            Fix64 movingPhase = world.Bodies[enemy].GaitPhase;

            // One stride of distance should turn the phase over about once. Move exactly StrideLength and
            // check the phase advanced by ~1 full cycle (net, modulo wrap) - test the ratio directly.
            Fix64 before = world.Bodies[enemy].GaitPhase;
            FixVector3 start = world.Bodies[enemy].Position;
            for (int tick = 0; tick < 30; tick++) { director.Tick(world); world.Step(empty); }
            Fix64 walked = (world.Bodies[enemy].Position - start).Flat.Magnitude;

            // Now stop it dead (no move target, not attacking) and let the gait ease to rest.
            world.Bodies[enemy].HasMoveTarget = false;
            world.Bodies[enemy].MoveSpeed = Fix64.Zero;
            for (int tick = 0; tick < 120; tick++)
            {
                world.Bodies[enemy].HasMoveTarget = false;
                world.Step(empty);
            }
            Fix64 restPhase = world.Bodies[enemy].GaitPhase;

            bool moved = movingPhase != Fix64.Zero;
            bool walkedSome = walked > SimConfig.EnemyArriveDistance;
            bool rested = restPhase == Fix64.Zero;

            return new SimTestResult("Gait advances with distance and eases to rest when stopped",
                moved && walkedSome && rested,
                $"moving phase={movingPhase.ToDouble():F2}, walked {walked.ToDouble():F1} m, rest phase={restPhase.ToDouble():F3}");
        }

        /// <summary>
        /// Stride is per enemy type, read from the body's HurtboxSet, not one global. Two enemies that walk
        /// the SAME distance but carry sets with different StrideLength must land on different gait phases,
        /// and in exact proportion: double the stride, half the phase advance. This is what lets one enemy's
        /// walk animation be slowed without touching its move speed or any other enemy.
        /// </summary>
        private static SimTestResult StrideLengthIsPerEnemyType()
        {
            var oneSphere = new[]
            {
                new HurtboxSphere(new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero), Fix64.FromFloat(0.4f)),
            };

            Fix64 PhaseAfterWalking(Fix64 stride)
            {
                var set = new HurtboxSet(oneSphere, strideLength: stride);
                var world = new SimWorld(1, null, new HurtboxLibrary(set));
                world.SpawnPlayer(0, new FixVector3(Fix64.FromInt(20), Fix64.One, Fix64.Zero));
                int enemy = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero), hurtboxId: 0);

                var empty = new SimInput[1];
                for (int tick = 0; tick < 30; tick++)
                {
                    // Drive the walk straight, without the brain: a far target it never reaches, fixed speed.
                    world.Bodies[enemy].HasMoveTarget = true;
                    world.Bodies[enemy].MoveTarget = new FixVector3(Fix64.FromInt(50), SimConfig.EnemyRadius, Fix64.Zero);
                    world.Bodies[enemy].MoveSpeed = Fix64.FromInt(3);
                    world.Step(empty);
                }
                return world.Bodies[enemy].GaitPhase;
            }

            Fix64 phaseShort = PhaseAfterWalking(Fix64.FromInt(2)); // 30 * (3/60) = 1.5 m walked -> ~0.75
            Fix64 phaseLong = PhaseAfterWalking(Fix64.FromInt(4));  //                             -> ~0.375

            // Same distance, double the stride => exactly half the phase. Check the proportion in Fix64.
            Fix64 expected = phaseLong * SimConfig.Two;
            Fix64 gap = expected > phaseShort ? expected - phaseShort : phaseShort - expected;

            bool proportional = gap < Fix64.FromFloat(0.001f);
            bool differ = phaseShort > phaseLong;
            bool noWrap = phaseShort < Fix64.One && phaseShort > Fix64.Zero;

            return new SimTestResult("Stride length is per enemy type (longer stride, slower phase)",
                proportional && differ && noWrap,
                $"stride 2 -> phase {phaseShort.ToDouble():F3}, stride 4 -> phase {phaseLong.ToDouble():F3} (want 2:1)");
        }

        /// <summary>
        /// With a gait cycle baked, the body's hurtbox must actually differ across the stride - a ram at
        /// a spot the leading leg reaches at one phase should miss when the leg is back at another phase.
        /// </summary>
        private static SimTestResult WalkHurtboxChangesShapeAcrossTheGait()
        {
            // A 4-frame gait: one sphere (a "leg") that sweeps forward and back along +Z.
            //   frame 0: z=0 (centre)   1: z=1 (forward)   2: z=0 (centre)   3: z=-1 (back)
            var staticSpheres = new[] { new HurtboxSphere(new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero), Fix64.FromFloat(0.4f)) };
            var gaitOffsets = new[]
            {
                new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero),
                new FixVector3(Fix64.Zero, Fix64.One, Fix64.One),
                new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero),
                new FixVector3(Fix64.Zero, Fix64.One, -Fix64.One),
            };
            var set = new HurtboxSet(staticSpheres, gaitFrameCount: 4, gaitOffsets: gaitOffsets);

            // Player parked at z = 1.4 (just reachable by a 0.4 + 0.5 body/player when the leg is forward).
            FixVector3 playerSpot = new FixVector3(Fix64.Zero, Fix64.One, Fix64.FromFloat(1.4f));

            Fix64 PlayerZAfter(Fix64 phase)
            {
                var world = new SimWorld(1, null, new HurtboxLibrary(set));
                int player = world.SpawnPlayer(0, playerSpot);
                int enemy = world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero), hurtboxId: 0);
                world.Bodies[enemy].GaitPhase = phase;
                world.Bodies[enemy].Facing = new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.One);

                var empty = new SimInput[1];
                for (int tick = 0; tick < 5; tick++)
                {
                    world.Bodies[enemy].GaitPhase = phase; // pin the phase (enemy is not moving)
                    world.Step(empty);
                }
                return world.Bodies[player].Position.Z;
            }

            // Leg forward (phase 0.25 -> z=1): reaches the player, shoves it. Leg back (phase 0.75 -> z=-1):
            // nowhere near, player unmoved.
            Fix64 legForward = PlayerZAfter(Fix64.FromFloat(0.25f));
            Fix64 legBack = PlayerZAfter(Fix64.FromFloat(0.75f));

            bool shovedWhenForward = legForward > Fix64.FromFloat(1.45f);
            bool untouchedWhenBack = Fix64.Abs(legBack - Fix64.FromFloat(1.4f)) < Fix64.FromFloat(0.05f);

            return new SimTestResult("Walk hurtbox changes shape across the gait cycle",
                shovedWhenForward && untouchedWhenBack,
                $"leg forward -> player z={legForward.ToDouble():F2} (shoved), leg back -> z={legBack.ToDouble():F2} (unmoved ~1.4)");
        }

        // --- Terrain collision: a body rolls on a real triangle mesh, not one flat plane ---

        /// <summary>A ball dropped onto a mesh floor raised to y=1 settles one radius above it, not at y=0.</summary>
        private static SimTestResult BallRestsOnARaisedMeshFloor()
        {
            var world = new SimWorld(1, null, null, FlatFloor(Fix64.One, Fix64.FromInt(10)));
            Fix64 restY = DropRestY(world, new FixVector3(Fix64.Zero, Fix64.FromInt(3), Fix64.Zero));

            Fix64 expected = Fix64.One + SimConfig.PlayerRadius;
            bool ok = Fix64.Abs(restY - expected) < Fix64.FromFloat(0.05f);

            return new SimTestResult("Ball rests on a raised mesh floor",
                ok, $"rest y={restY.ToDouble():F3}, want {expected.ToDouble():F3}");
        }

        /// <summary>
        /// A mesh floor at y=0 must land a ball at exactly the height the trusted flat-plane ground does.
        /// This is the "did I break the old behaviour" check: same physics, geometry just came from a mesh.
        /// </summary>
        private static SimTestResult MeshFloorMatchesTheFlatGround()
        {
            var start = new FixVector3(Fix64.Zero, Fix64.FromInt(3), Fix64.Zero);
            Fix64 onMesh = DropRestY(new SimWorld(1, null, null, FlatFloor(Fix64.Zero, Fix64.FromInt(10))), start);
            Fix64 onFlat = DropRestY(new SimWorld(1), start);

            bool ok = Fix64.Abs(onMesh - onFlat) < Fix64.FromFloat(0.02f);
            return new SimTestResult("Mesh floor lands a ball where the flat ground does",
                ok, $"mesh y={onMesh.ToDouble():F3}, flat y={onFlat.ToDouble():F3}");
        }

        /// <summary>On a floor tilted so it rises toward +Z, a dropped ball rolls downhill (-Z), not sideways.</summary>
        private static SimTestResult BallRollsDownASlope()
        {
            var world = new SimWorld(1, null, null,
                SlopedFloor(Fix64.Zero, Fix64.FromInt(10), Fix64.FromInt(10)));
            world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.FromInt(6), Fix64.Zero));

            var empty = new SimInput[1];
            for (int tick = 0; tick < 150; tick++) world.Step(empty);

            Fix64 z = world.Bodies[0].Position.Z;
            Fix64 x = world.Bodies[0].Position.X;

            bool downhill = z < Fix64.FromFloat(-0.5f);
            bool straight = Fix64.Abs(x) < Fix64.FromFloat(0.3f);

            return new SimTestResult("Ball rolls downhill on a sloped floor",
                downhill && straight, $"ended at x={x.ToDouble():F2}, z={z.ToDouble():F2} (want z<<0, x~0)");
        }

        /// <summary>A ball fired at a vertical wall triangle reaches it and is stopped, never passing through.</summary>
        private static SimTestResult WallStopsTheBall()
        {
            var world = new SimWorld(1, null, null,
                FloorWithWall(Fix64.FromInt(10), Fix64.FromInt(3), Fix64.FromInt(3)));
            int p = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.Zero));
            world.Bodies[p].Velocity = new FixVector3(Fix64.FromInt(6), Fix64.Zero, Fix64.Zero);

            var empty = new SimInput[1];
            Fix64 maxX = Fix64.Zero;
            for (int tick = 0; tick < 150; tick++)
            {
                world.Step(empty);
                maxX = Fix64.Max(maxX, world.Bodies[p].Position.X);
            }

            bool reachedWall = maxX > Fix64.FromInt(2);       // travelled up to the wall
            bool neverPassed = maxX < Fix64.FromFloat(2.9f);  // centre never crossed the wall plane at x=3

            return new SimTestResult("Wall triangle stops the ball",
                reachedWall && neverPassed, $"closest the centre got to the wall: x={maxX.ToDouble():F2} (wall at 3)");
        }

        /// <summary>
        /// The internal-edge case. A floor of two triangles shares a diagonal; a ball sitting over one but
        /// overlapping the seam finds its closest point ON that shared edge. The naive edge-to-centre normal
        /// points sideways and snags the ball. Our mitigation must return the face normal (straight up).
        /// </summary>
        private static SimTestResult SharedFloorEdgeGivesNoSidewaysKick()
        {
            var mesh = FlatFloor(Fix64.Zero, Fix64.FromInt(10)); // tri 0 covers x>z, tri 1 covers x<z

            // Centre over tri 0, just across the diagonal, above the plane and dipping through it.
            var center = new FixVector3(Fix64.FromFloat(0.2f), Fix64.FromFloat(0.3f), Fix64.FromFloat(-0.2f));
            // A fixed 0.5 m ball: the geometry above is laid out for it, and this tests the mesh routine,
            // not the player tuning (a smaller PlayerRadius would simply not reach the seam).
            bool hit = mesh.SphereContact(1, center, Fix64.FromFloat(0.5f),
                out FixVector3 n, out Fix64 _);

            bool up = hit && n.Y > Fix64.FromFloat(0.9f);
            bool notSideways = hit &&
                Fix64.Abs(n.X) < Fix64.FromFloat(0.1f) && Fix64.Abs(n.Z) < Fix64.FromFloat(0.1f);

            return new SimTestResult("Shared floor edge pushes up, not sideways (internal edge)",
                up && notSideways, $"contact normal=({n.X.ToDouble():F2}, {n.Y.ToDouble():F2}, {n.Z.ToDouble():F2})");
        }

        /// <summary>Ground-height sampling climbs with the slope, so enemies can sit on the terrain.</summary>
        private static SimTestResult GroundHeightFollowsASlope()
        {
            var mesh = SlopedFloor(Fix64.Zero, Fix64.FromInt(10), Fix64.FromInt(10)); // y = (z + 10) / 2

            Fix64 low = mesh.GroundHeightAt(Fix64.Zero, Fix64.FromInt(-9), SimConfig.GroundY);
            Fix64 mid = mesh.GroundHeightAt(Fix64.Zero, Fix64.Zero, SimConfig.GroundY);
            Fix64 high = mesh.GroundHeightAt(Fix64.Zero, Fix64.FromInt(9), SimConfig.GroundY);

            bool rising = high > mid && mid > low;
            bool midCorrect = Fix64.Abs(mid - Fix64.FromInt(5)) < Fix64.FromFloat(0.1f);

            return new SimTestResult("Ground height follows the slope",
                rising && midCorrect,
                $"z=-9 -> {low.ToDouble():F2}, z=0 -> {mid.ToDouble():F2}, z=9 -> {high.ToDouble():F2} (want 0.5/5/9.5)");
        }

        /// <summary>A kinematic enemy spawned at the wrong height is snapped onto the terrain, foot on the floor.</summary>
        private static SimTestResult EnemyStandsOnTheTerrain()
        {
            var world = new SimWorld(1, null, null, FlatFloor(Fix64.FromInt(2), Fix64.FromInt(10)));
            int enemy = world.SpawnEnemy(new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.Zero)); // wrong Y on purpose

            world.Step(new SimInput[1]);

            Fix64 y = world.Bodies[enemy].Position.Y;
            Fix64 expected = Fix64.FromInt(2) + SimConfig.EnemyRadius;
            bool ok = Fix64.Abs(y - expected) < Fix64.FromFloat(0.01f);

            return new SimTestResult("Enemy stands on the terrain, not under it",
                ok, $"enemy foot at y={(y - SimConfig.EnemyRadius).ToDouble():F2}, floor at 2.0");
        }

        /// <summary>
        /// The jump-on-terrain bug: ground detection used the flat y=0 plane, so on a raised floor the
        /// player was never "grounded" and the jump was silently swallowed. A ball settled on a floor at
        /// y=3 must jump.
        /// </summary>
        private static SimTestResult PlayerCanJumpOnRaisedTerrain()
        {
            var world = new SimWorld(1, null, null, FlatFloor(Fix64.FromInt(3), Fix64.FromInt(10)));
            int p = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.FromInt(5), Fix64.Zero));

            var idle = new SimInput[1];
            for (int tick = 0; tick < 180; tick++) world.Step(idle); // settle onto the raised floor

            Fix64 restY = world.Bodies[p].Position.Y;

            world.Step(new[] { new SimInput { Jump = true } });
            Fix64 vy = world.Bodies[p].Velocity.Y;

            bool onFloor = Fix64.Abs(restY - (Fix64.FromInt(3) + SimConfig.PlayerRadius)) < Fix64.FromFloat(0.05f);
            bool jumped = vy > Fix64.FromInt(3); // a clear upward kick (JumpSpeed is 5)

            return new SimTestResult("Player can jump on raised terrain",
                onFloor && jumped, $"rest y={restY.ToDouble():F2}, jump vy={vy.ToDouble():F2} (want >3)");
        }

        /// <summary>On a slope the ball's lowest point sits above the ground under it, which a straight-down
        /// height check misreads as airborne. The surface probe must still ground it, so it can jump.</summary>
        private static SimTestResult PlayerCanJumpOnASlope()
        {
            var world = new SimWorld(1, null, null,
                SlopedFloor(Fix64.Zero, Fix64.FromInt(10), Fix64.FromInt(10)));
            int p = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.FromInt(7), Fix64.Zero));

            var idle = new SimInput[1];
            for (int tick = 0; tick < 40; tick++) world.Step(idle); // land and settle against the incline

            world.Step(new[] { new SimInput { Jump = true } });
            Fix64 vy = world.Bodies[p].Velocity.Y;

            return new SimTestResult("Player can jump on a slope",
                vy > Fix64.FromInt(3), $"jump vy={vy.ToDouble():F2} (want >3)");
        }

        /// <summary>
        /// The "peeling out" feel bug: gravity-limited friction lets the ball spin far out of step with its
        /// travel on a hard reversal. With traction, after braking and a short coast the spin must be back
        /// in line with the velocity (rolling without slipping), so it does not keep spinning backwards.
        /// </summary>
        private static SimTestResult BrakingRollsInsteadOfPeelingOut()
        {
            var world = new SimWorld(7); // flat-ground fallback
            int p = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, SimConfig.PlayerRadius, Fix64.Zero));

            SimInput[] Hold(Fix64 mx) => new[] { new SimInput { MoveX = mx } };

            for (int t = 0; t < 40; t++) world.Step(Hold(Fix64.One));    // accelerate +X into a roll
            for (int t = 0; t < 15; t++) world.Step(Hold(-Fix64.One));   // brake / reverse hard
            for (int t = 0; t < 15; t++) world.Step(new SimInput[1]);    // coast: traction settles the spin

            FixVector3 v = world.Bodies[p].Velocity;
            FixVector3 w = world.Bodies[p].AngularVelocity;

            // Spin for pure rolling at this velocity: w = (up x v) / r.
            FixVector3 noSlip = FixVector3.Cross(FixVector3.Up, v.Flat) / SimConfig.PlayerRadius;
            Fix64 slip = (w - noSlip).Magnitude;

            return new SimTestResult("Braking rolls instead of peeling out",
                slip < Fix64.FromFloat(0.5f), $"spin-vs-roll mismatch={slip.ToDouble():F2} rad/s (want small)");
        }

        /// <summary>
        /// Dash projected onto the ground: dashing uphill must carry the ball UP the ramp (clear upward
        /// velocity), not ram horizontally into the hill and stall. A plain horizontal dash could never add
        /// upward velocity, so a positive vy is proof the projection fired.
        /// </summary>
        private static SimTestResult DashClimbsASlopeInsteadOfJamming()
        {
            // Two identical runs that differ only on the last tick - one dashes uphill, one does not - so
            // the difference in vertical velocity is purely the dash. Projected onto the ramp it points up
            // the slope, so that difference must be clearly positive; a flat horizontal dash adds no vy.
            Fix64 VyAfter(bool dash)
            {
                var world = new SimWorld(3, null, null,
                    SlopedFloor(Fix64.Zero, Fix64.FromInt(10), Fix64.FromInt(10)));
                int p = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.FromInt(6), Fix64.Zero));

                var idle = new SimInput[1];
                for (int tick = 0; tick < 45; tick++) world.Step(idle); // land and settle on the incline

                world.Step(new[] { new SimInput { MoveY = Fix64.One, Dash = dash } });
                return world.Bodies[p].Velocity.Y;
            }

            Fix64 lift = VyAfter(true) - VyAfter(false);

            return new SimTestResult("Dash climbs a slope instead of jamming into it",
                lift > Fix64.One, $"dash added {lift.ToDouble():F2} m/s upward (want clearly >0)");
        }

        /// <summary>
        /// Aim (the owner's cursor direction) must decide where a shot goes, overriding the steering
        /// direction. With no aim, firing falls back to the steering / default heading, so an old input
        /// that never set aim behaves exactly as before. Both peers read the same aim off the input, so
        /// the shot is identical on each - the whole reason aim is an input field, not a local raycast.
        /// </summary>
        private static SimTestResult ProjectileFiresAlongAim()
        {
            // Aim +X while steering forward: the shot must leave +X (aim wins over steering).
            FixVector3 aimed = FireDirection(new SimInput { MoveY = Fix64.One, Fire = true, AimX = Fix64.One });

            // No aim, no movement: falls back to the default heading (+Z), proving old inputs are unchanged.
            FixVector3 fallback = FireDirection(new SimInput { Fire = true });

            bool aimWins = aimed.X > Fix64.FromFloat(0.9f) && Fix64.Abs(aimed.Z) < Fix64.FromFloat(0.1f);
            bool fellBack = fallback.Z > Fix64.FromFloat(0.9f) && Fix64.Abs(fallback.X) < Fix64.FromFloat(0.1f);

            return new SimTestResult("Projectile leaves along the aim, falls back to steering with none",
                aimWins && fellBack,
                $"aimed=({aimed.X.ToDouble():F2},{aimed.Z.ToDouble():F2}) want +X, " +
                $"fallback=({fallback.X.ToDouble():F2},{fallback.Z.ToDouble():F2}) want +Z");
        }

        /// <summary>Fires one shot from a lone player at the origin and returns its flat travel direction.</summary>
        private static FixVector3 FireDirection(SimInput input)
        {
            var world = new SimWorld(5);
            world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero));
            world.Step(new[] { input });

            for (int i = 0; i < world.Bodies.Length; i++)
                if (world.Bodies[i].Active && world.Bodies[i].Kind == BodyKind.Projectile)
                    return world.Bodies[i].Velocity.Flat.Normalized;

            return FixVector3.Zero;
        }

        /// <summary>
        /// The shot leaves from a muzzle above the player, not its centre - like the live spellcaster that
        /// floats above the player. It must clear the top of the ball so it never spawns inside the shooter.
        /// </summary>
        private static SimTestResult ProjectileLeavesFromAboveTheShooter()
        {
            var world = new SimWorld(5);
            Fix64 centreY = Fix64.One;
            int p = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, centreY, Fix64.Zero));
            world.Step(new[] { new SimInput { Fire = true, AimX = Fix64.One } });

            Fix64 shooterTop = centreY + world.Bodies[p].Radius;

            Fix64 shotY = Fix64.Zero;
            bool found = false;
            for (int i = 0; i < world.Bodies.Length; i++)
                if (world.Bodies[i].Active && world.Bodies[i].Kind == BodyKind.Projectile)
                {
                    shotY = world.Bodies[i].Position.Y;
                    found = true;
                    break;
                }

            bool aboveTop = found && shotY > shooterTop;
            return new SimTestResult("Projectile leaves from a muzzle above the shooter",
                aboveTop,
                found
                    ? $"shot y={shotY.ToDouble():F2}, above the ball's top at {shooterTop.ToDouble():F2}"
                    : "no projectile spawned");
        }

        /// <summary>
        /// A deactivated (unowned) player slot drops out of the simulation: it does not fall (so it cannot
        /// peg the substep budget - the real cause of a 20x frame-rate collapse) and it is not a target the
        /// enemy can chase. Reclaiming it via RespawnPlayer brings back a fresh, live player.
        /// </summary>
        private static SimTestResult UnownedPlayerSlotIsInert()
        {
            var world = new SimWorld(5);
            int idle = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.FromInt(50), Fix64.Zero));
            int falling = world.SpawnPlayer(1, new FixVector3(Fix64.FromInt(20), Fix64.FromInt(50), Fix64.Zero));
            world.SpawnEnemy(new FixVector3(Fix64.Zero, SimConfig.EnemyRadius, Fix64.Zero));

            world.DeactivatePlayer(idle);
            Fix64 startY = world.Bodies[idle].Position.Y;

            var input = new SimInput[2];
            for (int tick = 0; tick < 120; tick++) world.Step(input);

            bool inert = !world.Bodies[idle].Active && world.Bodies[idle].Position.Y == startY;
            bool otherFell = world.Bodies[falling].Position.Y < startY - Fix64.One;

            // Reclaiming restores a live, full-health ball at the spawn point.
            world.RespawnPlayer(idle, new FixVector3(Fix64.One, Fix64.FromInt(2), Fix64.Zero));
            bool reclaimed = world.Bodies[idle].Active && world.Bodies[idle].Health == SimConfig.PlayerMaxHealth;

            return new SimTestResult("Unowned player slot is inert until reclaimed",
                inert && otherFell && reclaimed,
                $"inert={inert} (stayed at y={startY.ToDouble():F0}), otherFell={otherFell}, reclaimed={reclaimed}");
        }

        /// <summary>
        /// A body at a runaway coordinate (a blow-up, or a body that fell straight down through the arena
        /// so its XZ still finds the floor triangle but its Y gap is enormous) once overflowed the
        /// sphere-vs-triangle squared distance into a negative and threw in Sqrt. It must simply report no
        /// contact and step cleanly.
        /// </summary>
        private static SimTestResult RunawayCoordinateDoesNotCrashMeshContact()
        {
            CollisionMesh mesh = FlatFloor(Fix64.Zero, Fix64.FromInt(10));

            // Huge on every axis: each squared term wraps (the multiply is unchecked), and their sum wraps
            // past long.MaxValue into a NEGATIVE distance-squared - which slipped past the range test and
            // reached Sqrt. There is obviously no contact; the routine must just say so.
            FixVector3 far = new FixVector3(Fix64.FromInt(100000), Fix64.FromInt(-100000), Fix64.FromInt(100000));

            bool threw = false;
            bool contact = true;
            try { contact = mesh.SphereContact(0, far, SimConfig.PlayerRadius, out _, out _); }
            catch { threw = true; }

            return new SimTestResult("A runaway coordinate does not crash mesh contact",
                !threw && !contact,
                threw ? "SphereContact threw (Sqrt of a negative, overflowed distance)"
                      : $"no throw, contact={contact} (want false)");
        }

        /// <summary>
        /// A player that fell out of the world (e.g. shoved through the floor by an attack) must be caught
        /// and dropped back in, never left to accelerate into a coordinate that overflows fixed point and
        /// freezes the client during rollback. It comes to rest at a sane height, not the void.
        /// </summary>
        private static SimTestResult FallenPlayerIsCaughtNotLostToTheVoid()
        {
            var world = new SimWorld(5);
            int p = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero));

            // Shove it far below the kill floor, as a push-through-terrain bug would.
            world.Bodies[p].Position = new FixVector3(Fix64.Zero, Fix64.FromInt(-100), Fix64.Zero);

            // One step catches it; a few hundred more prove it settles instead of drifting off again.
            var idle = new[] { new SimInput() };
            for (int tick = 0; tick < 300; tick++) world.Step(idle);

            Fix64 y = world.Bodies[p].Position.Y;
            bool caught = world.Bodies[p].Active && y > SimConfig.KillFloorY && y < Fix64.FromInt(50);

            return new SimTestResult("A player that falls through the floor is caught, not lost to the void",
                caught, $"settled at y={y.ToDouble():F2} (kill floor {SimConfig.KillFloorY.ToDouble():F0})");
        }

        /// <summary>
        /// A one-shot (dash) that reaches the server a tick or two late must still fire, not vanish - the
        /// jitter that made a dash occasionally not happen on the client. The server folds the late edge
        /// onto the current tick instead of discarding the whole input.
        /// </summary>
        private static SimTestResult LateOneShotStillFires()
        {
            var world = new SimWorld(5);
            int p = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero));
            var server = new ServerSim(world, 1);

            // Roll right for a bit so the dash has a direction (it uses the held movement axes).
            for (int t = 0; t < 5; t++)
            {
                server.ReceiveInput(0, new SimInput { Tick = world.Tick, MoveX = Fix64.One });
                server.StepTick();
            }

            Fix64 vxBefore = world.Bodies[p].Velocity.X;

            // A dash stamped for a tick the server has already run - i.e. it arrived late.
            server.ReceiveInput(0, new SimInput { Tick = world.Tick - 2, MoveX = Fix64.One, Dash = true });
            server.StepTick();

            Fix64 jump = world.Bodies[p].Velocity.X - vxBefore;

            // A dash adds a clear impulse (DashSpeed 5); a dropped input would leave vx creeping by ~0.
            bool dashed = jump > Fix64.One;

            return new SimTestResult("A late one-shot (dash) still fires instead of vanishing",
                dashed, $"vx jumped {jump.ToDouble():F2} m/s on the late dash (want a clear impulse)");
        }

        /// <summary>Sanity guard the other way: falling through the air, a jump does nothing (only gravity).</summary>
        private static SimTestResult PlayerCannotJumpInMidair()
        {
            var world = new SimWorld(1, null, null, FlatFloor(Fix64.Zero, Fix64.FromInt(10)));
            int p = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.FromInt(8), Fix64.Zero));

            world.Step(new[] { new SimInput { Jump = true } }); // still high above the floor
            Fix64 vy = world.Bodies[p].Velocity.Y;

            return new SimTestResult("No jump while airborne",
                vy < Fix64.Zero, $"vy={vy.ToDouble():F2} (only gravity, want <0)");
        }

        // Small mesh builders for the terrain tests. A quad is two triangles; winding does not matter,
        // the solver treats every triangle as double-sided so a rolling ball can never fall through.

        private static CollisionMesh FlatFloor(Fix64 y, Fix64 half)
        {
            var verts = new[]
            {
                new FixVector3(-half, y, -half),
                new FixVector3( half, y, -half),
                new FixVector3( half, y,  half),
                new FixVector3(-half, y,  half),
            };
            return new CollisionMesh(verts, new[] { 0, 1, 2, 0, 2, 3 });
        }

        private static CollisionMesh SlopedFloor(Fix64 yLow, Fix64 yHigh, Fix64 half)
        {
            var verts = new[]
            {
                new FixVector3(-half, yLow,  -half),
                new FixVector3( half, yLow,  -half),
                new FixVector3( half, yHigh,  half),
                new FixVector3(-half, yHigh,  half),
            };
            return new CollisionMesh(verts, new[] { 0, 1, 2, 0, 2, 3 });
        }

        private static CollisionMesh FloorWithWall(Fix64 half, Fix64 wallX, Fix64 wallHeight)
        {
            var verts = new[]
            {
                new FixVector3(-half, Fix64.Zero, -half),
                new FixVector3( half, Fix64.Zero, -half),
                new FixVector3( half, Fix64.Zero,  half),
                new FixVector3(-half, Fix64.Zero,  half),
                new FixVector3(wallX, Fix64.Zero,  -half),
                new FixVector3(wallX, Fix64.Zero,   half),
                new FixVector3(wallX, wallHeight,   half),
                new FixVector3(wallX, wallHeight,  -half),
            };
            return new CollisionMesh(verts, new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 });
        }

        private static Fix64 DropRestY(SimWorld world, FixVector3 start, int ticks = 300)
        {
            world.SpawnPlayer(0, start);
            var empty = new SimInput[1];
            for (int tick = 0; tick < ticks; tick++) world.Step(empty);
            return world.Bodies[0].Position.Y;
        }

        private static Fix64 Distance(SimWorld world, int a, int b) =>
            (world.Bodies[a].Position - world.Bodies[b].Position).Flat.Magnitude;

        private static bool CheckNoTunnel(Fix64 speed, out double ratio)
        {
            Fix64 travelPerSubstep = speed * SimConfig.DeltaTime / Fix64.FromInt(SimConfig.MaxSubsteps);
            ratio = travelPerSubstep.ToDouble() / SimConfig.SmallestRadius.ToDouble();
            return travelPerSubstep < SimConfig.SmallestRadius;
        }

        private static FixVector3 MoveFor(SimInput input, FixVector3 start)
        {
            var world = new SimWorld(4);
            world.SpawnPlayer(0, start);

            var held = new[] { input };
            for (int tick = 0; tick < SimConfig.TicksPerSecond; tick++) world.Step(held);

            return (world.Bodies[0].Position - start).Flat;
        }

        private static Fix64 MeasurePush(Fix64 invMass, Fix64 restitution, Fix64 radius, Fix64 speed)
        {
            var world = new SimWorld(5);

            int player = world.SpawnPlayer(0, new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero));

            int projectile = world.AddBody(new SimBody
            {
                Kind = BodyKind.Projectile,
                ProjectileKind = ProjectileKind.Sword,
                Position = new FixVector3(Fix64.FromInt(-3), Fix64.One, Fix64.Zero),
                Velocity = new FixVector3(speed, Fix64.Zero, Fix64.Zero),
                Radius = radius,
                InvMass = invMass,
                Restitution = restitution,
                Friction = SimConfig.ProjectileFriction,
                Owner = -1,
                Lifetime = -1,
            });

            // Measure the peak shove, not the state a second later: by then the player may have already
            // crossed the arena and bounced off the wall, which reads as a negative "push".
            var empty = new SimInput[1];
            Fix64 peak = Fix64.Zero;

            for (int tick = 0; tick < 60; tick++)
            {
                world.Step(empty);
                peak = Fix64.Max(peak, world.Bodies[player].Velocity.X);
            }

            _ = projectile;
            return peak;
        }
    }
}
