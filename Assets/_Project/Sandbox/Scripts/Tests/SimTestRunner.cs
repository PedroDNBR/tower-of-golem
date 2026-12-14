using System.Collections.Generic;
using TW.Sandbox.Sim;
using UnityEngine;

namespace TW.Sandbox.Tests
{
    /// <summary>
    /// Runs the netcode invariants from inside Unity. The same suite runs headless in a console, which is
    /// the point: a reconciliation regression shows up as a failed assertion, not as something you squint at
    /// across two editors.
    /// </summary>
    public class SimTestRunner : MonoBehaviour
    {
        [SerializeField] private bool runOnStart = true;

        private void Start()
        {
            if (runOnStart) Run();
        }

        [ContextMenu("Run sim tests")]
        public void Run()
        {
            List<SimTestResult> results = SimTestSuite.RunAll();

            bool allPassed = true;
            foreach (SimTestResult result in results)
                if (!result.Passed) allPassed = false;

            string report = SimTestSuite.Format(results);

            if (allPassed) Debug.Log($"Sim invariants OK\n{report}", this);
            else Debug.LogError($"Sim invariants FAILED\n{report}", this);
        }
    }
}
