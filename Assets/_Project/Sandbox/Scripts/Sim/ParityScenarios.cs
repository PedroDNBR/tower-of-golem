using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TW.Sandbox.Sim
{
    /// <summary>
    /// The sim side of the parity probe: runs the same scripted player trials as
    /// <c>TW.Sandbox.Parity.LiveParityProbe</c> runs against the original PhysX game, and reports the same
    /// metrics in the same format, so the two can be read side by side. Pure C#, so it runs headless too.
    /// </summary>
    public static class ParityScenarios
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private struct Sample
        {
            public float T;
            public string Phase;
            public float X, Y, Z, Vx, Vy, Vz;
            public float SpeedXZ => (float)Math.Sqrt(Vx * Vx + Vz * Vz);
        }

        public static string PlayerTrials(Func<SimWorld> makeWorld, FixVector3 start)
        {
            var sb = new StringBuilder();
            SimWorld world = makeWorld();
            int slot = world.SpawnPlayer(0, start);
            var inputs = new SimInput[1];
            float tick = 1f / SimConfig.TicksPerSecond;

            sb.AppendLine($"player: radius={world.Bodies[slot].Radius.ToFloat().ToString(Inv)} torqueAccel={SimConfig.TorqueAccel.ToFloat().ToString(Inv)} " +
                          $"maxAngular={SimConfig.MaxAngularSpeed.ToFloat().ToString(Inv)} angDamp={SimConfig.AngularDamping.ToFloat().ToString(Inv)} " +
                          $"jump={SimConfig.JumpSpeed.ToFloat().ToString(Inv)} dash={SimConfig.DashSpeed.ToFloat().ToString(Inv)} rollGrip={SimConfig.RollGrip.ToFloat().ToString(Inv)}");

            void Run(int ticks, SimInput input, List<Sample> into, string phase, ref float t)
            {
                for (int i = 0; i < ticks; i++)
                {
                    input.Tick = world.Tick;
                    inputs[0] = input;
                    world.Step(inputs);
                    t += tick;
                    if (into == null) continue;
                    ref SimBody b = ref world.Bodies[slot];
                    into.Add(new Sample
                    {
                        T = t, Phase = phase,
                        X = b.Position.X.ToFloat(), Y = b.Position.Y.ToFloat(), Z = b.Position.Z.ToFloat(),
                        Vx = b.Velocity.X.ToFloat(), Vy = b.Velocity.Y.ToFloat(), Vz = b.Velocity.Z.ToFloat(),
                    });
                }
            }

            void PlaceStill()
            {
                ref SimBody b = ref world.Bodies[slot];
                b.Position = start;
                b.Velocity = FixVector3.Zero;
                b.AngularVelocity = FixVector3.Zero;
            }

            int Ticks(float seconds) => (int)Math.Round(seconds * SimConfig.TicksPerSecond);
            var none = new SimInput();
            var right = new SimInput { MoveX = Fix64.One };

            // 1+2. drive +X for 4 s from rest, then release for 4 s.
            float t = 0;
            Run(Ticks(1.5f), none, null, null, ref t);
            var drive = new List<Sample>();
            t = 0;
            Run(Ticks(4f), right, drive, "drive", ref t);
            Run(Ticks(4f), none, drive, "coast", ref t);
            Summarize(sb, drive);

            // 3. jump from rest.
            PlaceStill();
            Run(Ticks(3f), none, null, null, ref t);
            float y0 = world.Bodies[slot].Position.Y.ToFloat();
            var jump = new List<Sample>();
            t = 0;
            Run(1, new SimInput { Jump = true }, jump, "jump", ref t);
            Run(Ticks(2f) - 1, none, jump, "jump", ref t);
            float peak = float.MinValue, peakT = 0;
            foreach (var s in jump) if (s.Y > peak) { peak = s.Y; peakT = s.T; }
            sb.AppendLine($"jump: rise={(peak - y0).ToString("F3", Inv)} m at t={peakT.ToString("F3", Inv)} s");

            // 4. dash from rest along +X (the sim needs a direction on the dash tick; live passes it as args).
            PlaceStill();
            Run(Ticks(3f), none, null, null, ref t);
            FixVector3 p0 = world.Bodies[slot].Position;
            var dash = new List<Sample>();
            t = 0;
            Run(1, new SimInput { MoveX = Fix64.One, Dash = true }, dash, "dash", ref t);
            Run(Ticks(2f) - 1, none, dash, "dash", ref t);
            float dashPeak = 0;
            foreach (var s in dash) dashPeak = Math.Max(dashPeak, s.SpeedXZ);
            Sample at1 = dash.Find(s => s.T >= 1f), last = dash[dash.Count - 1];
            float Flat(Sample s) => (float)Math.Sqrt(Sq(s.X - p0.X.ToFloat()) + Sq(s.Z - p0.Z.ToFloat()));
            sb.AppendLine($"dash: peakSpeed={dashPeak.ToString("F3", Inv)} m/s, travel1s={Flat(at1).ToString("F3", Inv)} m, travel2s={Flat(last).ToString("F3", Inv)} m");
            return sb.ToString();
        }

        private static float Sq(float v) => v * v;

        private static void Summarize(StringBuilder sb, List<Sample> samples)
        {
            float top = 0;
            foreach (var s in samples) if (s.Phase == "drive") top = Math.Max(top, s.SpeedXZ);
            float t50 = -1, t90 = -1, v1 = 0, v2 = 0, v4 = 0;
            foreach (var s in samples)
            {
                if (s.Phase != "drive") continue;
                float v = s.SpeedXZ;
                if (t50 < 0 && v >= 0.5f * top) t50 = s.T;
                if (t90 < 0 && v >= 0.9f * top) t90 = s.T;
                if (s.T <= 1f + 1e-4f) v1 = v;
                if (s.T <= 2f + 1e-4f) v2 = v;
                if (s.T <= 4f + 1e-4f) v4 = v;
            }

            Sample start = samples.Find(s => s.Phase == "coast");
            float vStart = start.SpeedXZ, tHalf = -1, tStop = -1;
            foreach (var s in samples)
            {
                if (s.Phase != "coast") continue;
                if (tHalf < 0 && s.SpeedXZ <= 0.5f * vStart) tHalf = s.T - start.T;
                if (tStop < 0 && s.SpeedXZ <= 0.1f * vStart) tStop = s.T - start.T;
            }
            Sample end = samples[samples.Count - 1];
            float coastDist = (float)Math.Sqrt(Sq(end.X - start.X) + Sq(end.Z - start.Z));

            sb.AppendLine($"drive: top={top.ToString("F3", Inv)} m/s v@1s={v1.ToString("F3", Inv)} v@2s={v2.ToString("F3", Inv)} " +
                          $"v@4s={v4.ToString("F3", Inv)} t50={t50.ToString("F3", Inv)} t90={t90.ToString("F3", Inv)}");
            sb.AppendLine($"coast: from={vStart.ToString("F3", Inv)} m/s halfAfter={tHalf.ToString("F3", Inv)} s " +
                          $"10%After={tStop.ToString("F3", Inv)} s distance4s={coastDist.ToString("F3", Inv)} m");
        }
    }
}
