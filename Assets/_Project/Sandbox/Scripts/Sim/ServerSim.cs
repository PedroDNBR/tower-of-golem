using System;

namespace TW.Sandbox.Sim
{
    /// <summary>
    /// The single authority. It owns every dynamic body, which is the whole point: a contact between two
    /// balls must be resolved by one simulation that owns both. No amount of precision fixes a collision
    /// that two machines each consider their own.
    /// </summary>
    public sealed class ServerSim
    {
        private const int BufferSize = 256;

        public readonly SimWorld World;

        private readonly SimInput[] inputsByOwner;
        private readonly SimInput[,] pending;
        private readonly bool[,] pendingValid;

        /// <summary>Inputs that arrived for a tick already simulated. Symptom of too small a jitter buffer.</summary>
        public int LateInputs { get; private set; }

        public ServerSim(SimWorld world, int ownerCount)
        {
            World = world;
            inputsByOwner = new SimInput[ownerCount];
            pending = new SimInput[ownerCount, BufferSize];
            pendingValid = new bool[ownerCount, BufferSize];
        }

        public void ReceiveInput(int owner, SimInput input)
        {
            if (owner < 0 || owner >= inputsByOwner.Length) return;

            if (input.Tick < World.Tick)
            {
                LateInputs++;

                // A late HELD axis is harmless - the repeat already covers it. But a late one-shot
                // (jump / dash / fire) would just vanish, which is why a dash occasionally did not fire on
                // the client under jitter. Fold only its edges into the tick about to run, so the action
                // still happens a tick or two late instead of being lost. The client predicted it earlier;
                // reconciliation settles the small timing difference.
                if (input.Jump || input.Dash || input.Fire) CarryEdgesToCurrentTick(owner, input);
                return;
            }

            int index = Index(input.Tick);
            pending[owner, index] = input;
            pendingValid[owner, index] = true;
        }

        private void CarryEdgesToCurrentTick(int owner, in SimInput late)
        {
            int index = Index(World.Tick);

            if (pendingValid[owner, index])
            {
                // The current tick already has an input; just OR the missed edges onto it.
                pending[owner, index].Jump |= late.Jump;
                pending[owner, index].Dash |= late.Dash;
                pending[owner, index].Fire |= late.Fire;
                return;
            }

            // Otherwise carry the last held axes (so a dash keeps its direction) and stamp on the edges.
            SimInput carried = inputsByOwner[owner];
            carried.Tick = World.Tick;
            carried.Jump = late.Jump;
            carried.Dash = late.Dash;
            carried.Fire = late.Fire;

            pending[owner, index] = carried;
            pendingValid[owner, index] = true;
        }

        /// <summary>Steps exactly one tick and returns the authoritative snapshot for it.</summary>
        public SimSnapshot StepTick()
        {
            int tick = World.Tick;
            int index = Index(tick);

            for (int owner = 0; owner < inputsByOwner.Length; owner++)
            {
                if (pendingValid[owner, index])
                {
                    inputsByOwner[owner] = pending[owner, index];
                    pendingValid[owner, index] = false;
                }
                else
                {
                    // Dropped or late: repeat last intent rather than stalling the whole simulation.
                    SimInput repeated = inputsByOwner[owner];
                    repeated.Tick = tick;
                    repeated.Jump = false;
                    repeated.Dash = false;
                    repeated.Fire = false;
                    inputsByOwner[owner] = repeated;
                }
            }

            World.Step(inputsByOwner);

            return SimSnapshot.Capture(World, inputsByOwner);
        }

        private static int Index(int tick) => ((tick % BufferSize) + BufferSize) % BufferSize;
    }
}
