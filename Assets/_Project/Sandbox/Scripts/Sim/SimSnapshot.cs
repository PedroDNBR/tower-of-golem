using System;

namespace TW.Sandbox.Sim
{
    /// <summary>
    /// Authoritative state after the server finished simulating <see cref="Tick"/>.
    /// Carries the inputs the server actually used, so a client can seed its guess for remote players
    /// instead of inventing one.
    /// </summary>
    public sealed class SimSnapshot
    {
        public int Tick;
        public ulong Checksum;
        public uint RandomState;
        public uint EnemyRandomState;
        public SimBody[] Bodies;
        public int[] Cooldowns;
        public SimInput[] Inputs;

        public static SimSnapshot Capture(SimWorld world, SimInput[] inputs)
        {
            var snapshot = new SimSnapshot
            {
                // World.Tick is the next tick to run, so the state we hold is the result of Tick - 1.
                Tick = world.Tick - 1,
                Checksum = world.Checksum(),
                RandomState = world.ExportRandomState(),
                EnemyRandomState = world.ExportEnemyRandomState(),
                Bodies = new SimBody[world.Bodies.Length],
                Cooldowns = new int[world.CooldownCount],
                Inputs = new SimInput[inputs.Length],
            };

            Array.Copy(world.Bodies, snapshot.Bodies, world.Bodies.Length);
            Array.Copy(inputs, snapshot.Inputs, inputs.Length);
            world.CopyCooldownsTo(snapshot.Cooldowns);

            return snapshot;
        }

        public void RestoreInto(SimWorld world)
        {
            Array.Copy(Bodies, world.Bodies, Bodies.Length);
            world.CopyCooldownsFrom(Cooldowns);
            world.ImportRandomState(RandomState);
            world.ImportEnemyRandomState(EnemyRandomState);
            world.Tick = Tick + 1;
        }
    }
}
