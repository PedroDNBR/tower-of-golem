using System;

namespace TW.Sandbox.Sim
{
    /// <summary>
    /// Client-side prediction with rollback reconciliation. Pure C# on purpose: the failure mode here
    /// (constant rubber-banding) is invisible in an editor and obvious in a test.
    ///
    /// The rule that makes it work: compare the server's state at tick T against the state THIS client
    /// predicted at tick T - never against its current state. Comparing different points in time reports
    /// a mismatch on every snapshot and corrects forever, even at zero latency.
    /// </summary>
    public sealed class PredictionClient
    {
        private const int BufferSize = 256;

        public readonly SimWorld World;
        public readonly int LocalOwner;

        /// <summary>Latest tick the server has confirmed for us.</summary>
        public int LastConfirmedTick { get; private set; } = -1;

        public int Rollbacks { get; private set; }
        public int ResimulatedTicks { get; private set; }
        public int LastSimulatedTick => World.Tick - 1;

        private readonly SimInput[] localInputs = new SimInput[BufferSize];
        private readonly bool[] localInputValid = new bool[BufferSize];
        private readonly ulong[] predictedChecksums = new ulong[BufferSize];
        private readonly bool[] checksumValid = new bool[BufferSize];

        /// <summary>Best guess at what everyone is doing right now; remote entries repeat their last input.</summary>
        private readonly SimInput[] inputsByOwner;

        /// <summary>
        /// Optional enemy brain. When present the client runs it every predicted AND replayed tick, exactly
        /// where the server runs it (before the step), so the client regenerates the same enemy intents
        /// instead of coasting on the last snapshot's MoveTarget. This is only sound because the AI state
        /// and its RNG now live in the synced world (Step 2 / Commit 1): re-running the brain from restored
        /// state reproduces the server's decisions, so a rollback replays enemies exactly like everything
        /// else. Null on peers with no enemies and in the pure prediction tests.
        /// </summary>
        private readonly EnemyDirector director;

        // --- Input-based reconciliation (Commit 3) ---
        // The server now sends the EXACT input every player used, every tick (cheap: a few bytes each), not
        // just at snapshot boundaries. authInputs holds those; usedInputs holds what THIS client guessed for
        // the remote players when it predicted each tick. When a frame reveals a guess was wrong, we replay
        // that stretch with the real inputs, so after the correction the client is exactly the server -
        // instead of re-diverging until the next full snapshot. The full snapshot stays as the anchor we
        // restore to and re-run from (and it still catches any drift a pure input replay could miss).
        private readonly SimInput[,] authInputs;   // [owner, tick] - what the server actually used
        private readonly bool[,] authInputValid;
        private readonly SimInput[,] usedInputs;   // [owner, tick] - what we predicted with
        private readonly bool[,] usedInputValid;

        private SimSnapshot lastAnchor;
        private int newestAuthTick = -1;

        public int InputCorrections { get; private set; }

        public PredictionClient(SimWorld world, int localOwner, int ownerCount, EnemyDirector director = null)
        {
            World = world;
            LocalOwner = localOwner;
            inputsByOwner = new SimInput[ownerCount];
            this.director = director;

            authInputs = new SimInput[ownerCount, BufferSize];
            authInputValid = new bool[ownerCount, BufferSize];
            usedInputs = new SimInput[ownerCount, BufferSize];
            usedInputValid = new bool[ownerCount, BufferSize];
        }

        /// <summary>
        /// Supplies a remote player's input for the tick about to be predicted. Real clients rarely know
        /// this in time, but it lets a test prove that prediction and the server run the same function.
        /// </summary>
        public void SetRemoteInput(int owner, SimInput input)
        {
            if (owner < 0 || owner >= inputsByOwner.Length || owner == LocalOwner) return;
            inputsByOwner[owner] = input;
        }

        /// <summary>Predicts one tick locally, without waiting for the server. Returns the input to send.</summary>
        public SimInput PredictTick(SimInput localInput)
        {
            int tick = World.Tick;
            localInput.Tick = tick;

            Store(tick, localInput);

            inputsByOwner[LocalOwner] = localInput;

            // Remember what we PREDICTED with this tick (self is real; the remotes are guesses = their last
            // known input, repeated). An input frame later compares against this to see if the guess held.
            RecordUsed(tick);

            // Decide, then execute - the exact order the server uses (director before the step), reading
            // the same pre-input world state. With no director this is the old body-follows-snapshot path.
            director?.Tick(World);
            World.Step(inputsByOwner);

            predictedChecksums[Index(tick)] = World.Checksum();
            checksumValid[Index(tick)] = true;

            return localInput;
        }

        /// <summary>
        /// Reconciles against authoritative state. If our prediction for that tick already matches,
        /// this costs nothing - which is why a correct client is silent at low latency instead of flickering.
        /// </summary>
        public void ApplySnapshot(SimSnapshot snapshot)
        {
            if (snapshot.Tick <= LastConfirmedTick) return; // stale or duplicate

            // Keep it as the reconciliation anchor: input frames replay forward FROM here, and a full
            // snapshot is the one thing that can re-anchor state a pure input replay could have drifted on.
            lastAnchor = snapshot;

            int resimulateTo = LastSimulatedTick;

            // The snapshot's inputs are authoritative for its own tick. Record them (both as the freshest
            // guess for the future and in the per-tick authoritative buffer) so a later replay is exact.
            for (int i = 0; i < inputsByOwner.Length && i < snapshot.Inputs.Length; i++)
            {
                if (i == LocalOwner) continue;
                inputsByOwner[i] = snapshot.Inputs[i];
                authInputs[i, Index(snapshot.Tick)] = snapshot.Inputs[i];
                authInputValid[i, Index(snapshot.Tick)] = true;
            }

            if (PredictionMatches(snapshot))
            {
                LastConfirmedTick = snapshot.Tick;
                return;
            }

            Rollbacks++;

            snapshot.RestoreInto(World);
            LastConfirmedTick = snapshot.Tick;

            // Our state for that tick is now the server's, by definition.
            predictedChecksums[Index(snapshot.Tick)] = snapshot.Checksum;
            checksumValid[Index(snapshot.Tick)] = true;

            ReplayWithAuth(snapshot.Tick + 1, resimulateTo);
        }

        /// <summary>
        /// Applies one authoritative input frame: the exact inputs the server used for <paramref name="tick"/>.
        /// If they disagree with what this client GUESSED for that already-simulated tick, the prediction
        /// downstream is wrong, so it replays from the anchor with the real inputs. Cheap and frequent
        /// (every tick), so corrections land within a latency instead of waiting for the next full snapshot.
        /// Delivered reliably in order, like the snapshot RPC, so ticks arrive without gaps.
        /// </summary>
        public void ApplyInputFrame(int tick, SimInput[] frameInputs)
        {
            bool contradicts = false;

            for (int o = 0; o < inputsByOwner.Length && o < frameInputs.Length; o++)
            {
                if (o == LocalOwner) continue; // our own input is authoritative locally; we never mispredict it

                authInputs[o, Index(tick)] = frameInputs[o];
                authInputValid[o, Index(tick)] = true;

                // Freshest known remote input becomes the guess for the ticks we have not confirmed yet.
                if (tick > newestAuthTick) inputsByOwner[o] = frameInputs[o];

                if (tick <= LastSimulatedTick && usedInputValid[o, Index(tick)]
                    && !SameIntent(frameInputs[o], usedInputs[o, Index(tick)]))
                    contradicts = true;
            }

            if (tick > newestAuthTick) newestAuthTick = tick;

            if (contradicts) ReconcileFromAnchor();
        }

        /// <summary>
        /// Restores the last full snapshot and replays forward with the authoritative inputs received since,
        /// so a mispredicted remote input is corrected exactly. The anchor bounds how far this ever resims
        /// (the snapshot interval plus the lead); without an anchor yet (just joined) there is nothing to
        /// replay from, so it waits for the first snapshot.
        /// </summary>
        private void ReconcileFromAnchor()
        {
            if (lastAnchor == null || lastAnchor.Tick > LastSimulatedTick) return;

            int resimulateTo = LastSimulatedTick;

            lastAnchor.RestoreInto(World);
            LastConfirmedTick = lastAnchor.Tick;
            predictedChecksums[Index(lastAnchor.Tick)] = lastAnchor.Checksum;
            checksumValid[Index(lastAnchor.Tick)] = true;

            InputCorrections++;
            ReplayWithAuth(lastAnchor.Tick + 1, resimulateTo);
        }

        /// <summary>
        /// The checksum this client currently holds for <paramref name="tick"/>, after any reconciliation.
        /// Lets a test assert the client's own state against the server instead of comparing the
        /// server's snapshot to itself.
        /// </summary>
        public bool ConfirmedChecksum(int tick, out ulong checksum)
        {
            int index = Index(tick);
            checksum = predictedChecksums[index];
            return checksumValid[index] && tick <= LastSimulatedTick;
        }

        private bool PredictionMatches(SimSnapshot snapshot)
        {
            int index = Index(snapshot.Tick);

            // Never predicted that tick (e.g. we just joined): nothing to compare, must accept.
            if (!checksumValid[index]) return false;
            if (snapshot.Tick > LastSimulatedTick) return false;

            return predictedChecksums[index] == snapshot.Checksum;
        }

        /// <summary>
        /// Replays a range using, per tick, the authoritative remote input if we have it (exact) and the
        /// last-known one otherwise (a guess that repeats, exactly as the server repeats a missing input).
        /// This is what makes an input-frame correction land on the server's state instead of near it.
        /// </summary>
        private void ReplayWithAuth(int fromTick, int toTick)
        {
            for (int tick = fromTick; tick <= toTick; tick++)
            {
                int index = Index(tick);

                inputsByOwner[LocalOwner] = localInputValid[index]
                    ? localInputs[index]
                    : SimInput.Empty(tick);

                for (int o = 0; o < inputsByOwner.Length; o++)
                {
                    if (o == LocalOwner) continue;
                    if (authInputValid[o, index]) inputsByOwner[o] = authInputs[o, index];
                    // else keep the last-known remote input already in inputsByOwner (repeat = server's rule)
                }

                RecordUsed(tick); // what we just replayed with is now what we "used" for this tick

                // Re-run the brain during replay too, from the restored state. The director's RNG lives in
                // the world, so this reproduces the server's enemy decisions for the resimulated ticks
                // rather than freezing them at whatever the last snapshot held.
                director?.Tick(World);
                World.Step(inputsByOwner);
                ResimulatedTicks++;

                predictedChecksums[index] = World.Checksum();
                checksumValid[index] = true;
            }
        }

        /// <summary>Records the inputs used for a tick, so a later input frame can tell if a guess was wrong.</summary>
        private void RecordUsed(int tick)
        {
            int index = Index(tick);
            for (int o = 0; o < inputsByOwner.Length; o++)
            {
                if (o == LocalOwner) continue;
                usedInputs[o, index] = inputsByOwner[o];
                usedInputValid[o, index] = true;
            }
        }

        /// <summary>
        /// Compares two inputs by the intent that actually CHANGES THE SIMULATION, ignoring the Tick stamp.
        /// Crucially it ignores aim EXCEPT on a firing tick: the sim only reads AimX/AimY inside the Fire
        /// branch (SpawnProjectile), so a different aim guess on a non-firing tick produces identical state
        /// and must NOT trigger a reconcile. Aim moves almost every tick (the mouse, and the player->cursor
        /// direction as the ball rolls), so comparing it unconditionally forced a rollback+replay every
        /// single tick - the ~15x resim blow-up. Movement and the one-shots always matter, so always compare.
        /// </summary>
        private static bool SameIntent(in SimInput a, in SimInput b)
        {
            if (a.MoveX != b.MoveX || a.MoveY != b.MoveY) return false;
            if (a.Jump != b.Jump || a.Dash != b.Dash || a.Fire != b.Fire) return false;

            // Aim only reaches the sim when a shot is actually fired this tick.
            if ((a.Fire || b.Fire) && (a.AimX != b.AimX || a.AimY != b.AimY)) return false;

            return true;
        }

        private void Store(int tick, in SimInput input)
        {
            int index = Index(tick);
            localInputs[index] = input;
            localInputValid[index] = true;
        }

        private static int Index(int tick) => ((tick % BufferSize) + BufferSize) % BufferSize;
    }
}
