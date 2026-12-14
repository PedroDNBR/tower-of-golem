using System.IO;
using System.Text;
using TW.Sandbox.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TW.Sandbox.View
{
    /// <summary>
    /// Runs the cross-machine determinism checksum in a BUILD - the editor menu (TW/Sandbox/Determinism
    /// Checksum) does not exist there. Drop this on any scene; the main menu is ideal, since no networking
    /// needs to run - the check is pure local computation.
    ///
    /// Press F9 (or tick Run On Start) and it: shows the checksums ON SCREEN (photograph it to compare
    /// between machines), writes them to a text file whose full path it logs, and logs them (Player.log).
    /// Any of the three lets you get the hex off a machine with no editor - a work laptop, a friend's PC,
    /// an INTEL box. Intel vs AMD and an IL2CPP build are the two things the editor-on-AMD test did not
    /// cover; identical hex here means the fixed-point sim is deterministic there too.
    /// </summary>
    public class DeterminismProbe : MonoBehaviour
    {
        [Tooltip("Run once automatically when the scene loads, in case pressing F9 is inconvenient.")]
        [SerializeField] private bool runOnStart;

        [Tooltip("Tick counts to checksum. A mismatch at the first differing checkpoint says roughly WHEN " +
                 "the two machines diverged.")]
        [SerializeField] private int[] checkpoints = { 600, 1800, 3600 };

        private string onScreen = "Press F9 to run the determinism checksum.";

        private void Start()
        {
            if (runOnStart) Run();
        }

        private void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame) Run();
        }

        private void Run()
        {
            var report = new StringBuilder();
            report.AppendLine("Determinism checksum (compare against the other machine):");
            foreach (int ticks in checkpoints)
                report.AppendLine($"  {ticks,5} ticks : {SimTestSuite.DeterminismChecksum(ticks):X16}");

            string path = Path.Combine(Application.persistentDataPath, "determinism_checksum.txt");
            try { File.WriteAllText(path, report.ToString()); }
            catch (IOException e) { report.AppendLine($"(could not write file: {e.Message})"); }

            onScreen = report.ToString();
            Debug.Log($"[Sandbox] {report}\n(also written to {path})");
        }

        private void OnGUI()
        {
            // Big, plain, and on top - so it reads clearly in a screenshot or a phone photo.
            var style = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.UpperLeft,
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(16, 16, 16, 16),
            };
            GUI.Label(new Rect(16, 16, 620, 180), onScreen, style);
        }
    }
}
