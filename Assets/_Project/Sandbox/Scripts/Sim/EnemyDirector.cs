using System.Collections.Generic;

namespace TW.Sandbox.Sim
{
    /// <summary>
    /// Runs every enemy brain each server tick and applies the intents to the sim. Also does the crowd
    /// control the old AICommander did: only so many enemies may crowd one player at once; the overflow
    /// is told to circle instead of piling on.
    ///
    /// Server-only. Its whole effect reaches clients through the sim state the intents produce, so it
    /// never has to be deterministic itself.
    /// </summary>
    public sealed class EnemyDirector
    {
        public int MaxAttackersPerPlayer = 4;

        private readonly List<EnemyBrain> brains = new List<EnemyBrain>();
        private readonly List<int> sortedPlayers = new List<int>(); // reused; keeps group order deterministic
        private readonly IWanderSource wander;

        public EnemyDirector(IWanderSource wander) => this.wander = wander;

        public IReadOnlyList<EnemyBrain> Brains => brains;

        public EnemyBrain Add(int bodyIndex, in EnemyArchetype archetype)
        {
            var brain = new EnemyBrain(bodyIndex, archetype);
            brains.Add(brain);
            return brain;
        }

        public void Remove(int bodyIndex) => brains.RemoveAll(b => b.BodyIndex == bodyIndex);

        /// <summary>Call once per server tick, before <see cref="SimWorld.Step"/>.</summary>
        public void Tick(SimWorld world)
        {
            AssignCircleRoles(world);

            foreach (EnemyBrain brain in brains)
            {
                if (!world.Bodies[brain.BodyIndex].Active) continue;

                EnemyIntent intent = brain.Think(world, wander);
                world.ApplyEnemyIntent(brain.BodyIndex, intent);
            }
        }

        /// <summary>
        /// Groups melee/dog enemies by the player they are nearest to, and past the cap tells the rest to
        /// circle. Ranged and fleeing citizens are left out - crowding is a melee problem.
        /// </summary>
        private void AssignCircleRoles(SimWorld world)
        {
            foreach (EnemyBrain brain in brains) world.Bodies[brain.BodyIndex].ForcedToCircle = false;

            var byPlayer = new Dictionary<int, List<EnemyBrain>>();

            foreach (EnemyBrain brain in brains)
            {
                if (brain.Archetype.Kind == EnemyArchetypeKind.Ranged) continue;
                if (brain.Archetype.Kind == EnemyArchetypeKind.Citizen) continue;
                if (!world.Bodies[brain.BodyIndex].Active) continue;

                int player = NearestPlayer(world, world.Bodies[brain.BodyIndex].Position, brain.Archetype.SightRange);
                if (player < 0) continue;

                if (!byPlayer.TryGetValue(player, out List<EnemyBrain> list))
                {
                    list = new List<EnemyBrain>();
                    byPlayer[player] = list;
                }
                list.Add(brain);
            }

            // Iterate the players in index order, NOT in the Dictionary's iteration order, which is not
            // guaranteed to match across .NET runtimes/machines. The groups are independent so today the
            // order does not change the result, but relying on that is a desync waiting to happen.
            sortedPlayers.Clear();
            sortedPlayers.AddRange(byPlayer.Keys);
            sortedPlayers.Sort();

            foreach (int player in sortedPlayers)
                AssignGroup(world, player, byPlayer[player]);
        }

        private void AssignGroup(SimWorld world, int player, List<EnemyBrain> group)
        {
            FixVector3 playerPos = world.Bodies[player].Position;

            // Nearest enemies get to press the attack; farther ones are sent to circle. The tie-break on
            // BodyIndex is not cosmetic: List.Sort is UNSTABLE, so two enemies at the exact same distance
            // (easy with symmetric spawns in fixed point) could order differently on two machines - a
            // different enemy told to circle - and the whole simulation would desync from that tick on.
            // A total order makes the result identical everywhere. This is exactly the class of bug a
            // one-machine determinism test cannot see.
            group.Sort((a, b) =>
            {
                Fix64 da = (world.Bodies[a.BodyIndex].Position - playerPos).Flat.SqrMagnitude;
                Fix64 db = (world.Bodies[b.BodyIndex].Position - playerPos).Flat.SqrMagnitude;
                int byDistance = da.CompareTo(db);
                return byDistance != 0 ? byDistance : a.BodyIndex.CompareTo(b.BodyIndex);
            });

            for (int i = 0; i < group.Count; i++)
            {
                EnemyBrain brain = group[i];
                if (i < MaxAttackersPerPlayer) continue;

                ref SimBody body = ref world.Bodies[brain.BodyIndex];
                body.ForcedToCircle = true;
                body.CircleOffset = RingOffset(i, group.Count);
            }
        }

        /// <summary>
        /// Spreads circling enemies evenly around the player without trig: eight fixed compass points,
        /// scaled outward. Enough spread for a crowd, and it stays exact.
        /// </summary>
        private static FixVector3 RingOffset(int index, int count)
        {
            // Eight unit-ish directions on the ground plane; the diagonal ones are deliberately not
            // normalised, which only varies the ring radius slightly and keeps the numbers exact.
            FixVector3[] directions =
            {
                new FixVector3(Fix64.One, Fix64.Zero, Fix64.Zero),
                new FixVector3(-Fix64.One, Fix64.Zero, Fix64.Zero),
                new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.One),
                new FixVector3(Fix64.Zero, Fix64.Zero, -Fix64.One),
                new FixVector3(Fix64.Half, Fix64.Zero, Fix64.Half),
                new FixVector3(-Fix64.Half, Fix64.Zero, Fix64.Half),
                new FixVector3(Fix64.Half, Fix64.Zero, -Fix64.Half),
                new FixVector3(-Fix64.Half, Fix64.Zero, -Fix64.Half),
            };

            FixVector3 dir = directions[index % directions.Length];
            Fix64 ring = Fix64.FromInt(5) + Fix64.FromInt(index / directions.Length);
            return dir * ring;
        }

        private static int NearestPlayer(SimWorld world, FixVector3 from, Fix64 within)
        {
            int best = -1;
            Fix64 bestSqr = within * within;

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
}
