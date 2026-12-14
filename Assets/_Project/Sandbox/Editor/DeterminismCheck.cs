using TW.Sandbox.Sim;
using UnityEditor;
using UnityEngine;

namespace TW.Sandbox.EditorTools
{
    /// <summary>
    /// The cross-machine determinism check. Playing a build and seeing if it "feels right" does NOT test
    /// determinism: the live netcode sends full-state snapshots that correct the client every few ticks, so
    /// two machines computing different states would still look fine - the snapshot hides the drift. This
    /// runs the same fixed, input-driven scenario the headless suite uses and prints its checksum.
    ///
    /// To actually prove the sim is bit-identical across two computers: run this on BOTH machines and
    /// compare the printed hex. Identical = the fixed-point sim (players, enemy AI, collisions) is
    /// deterministic across those CPUs, so input-only networking is safe. Different = there is still a
    /// cross-machine divergence to hunt, and the checkpoint where they first differ says roughly where.
    ///
    /// This runs in Unity's own runtime (Mono in the editor), which is what matters - the console harness
    /// runs on .NET and cannot vouch for Unity. Run it from a BUILD too (same menu path) if you ship IL2CPP.
    /// </summary>
    public static class DeterminismCheck
    {
        [MenuItem("TW/Sandbox/Determinism Checksum")]
        private static void LogChecksum()
        {
            // A few checkpoints, so a mismatch tells you roughly WHEN the two machines diverged.
            int[] checkpoints = { 600, 1800, 3600 };

            var report = new System.Text.StringBuilder();
            report.AppendLine("[Sandbox] Determinism checksum — run on BOTH machines and compare the hex:");
            foreach (int ticks in checkpoints)
                report.AppendLine($"  {ticks,5} ticks : {SimTestSuite.DeterminismChecksum(ticks):X16}");
            report.Append("Identical on both PCs = the sim is bit-identical across your CPUs.");

            Debug.Log(report.ToString());
        }
    }
}
