using UnityEngine;

namespace TW.Sandbox.View
{
    /// <summary>
    /// Absorbs the gameplay animation events the live rig fires, so the console stays readable.
    ///
    /// These events are NOT ignored in the sandbox - they are baked. The Attack Baker reads
    /// EnableDamageColliders/DisableDamageColliders into hitbox windows and CanRotate into turning
    /// windows at import time, and the simulation evaluates that table. Firing them again at runtime
    /// would be the animation driving gameplay, which is exactly what the bake exists to prevent.
    ///
    /// Without this, Unity logs "has no receiver!" dozens of times per swing, and real warnings - a
    /// missing Animator, an unmapped attack state - are impossible to spot in the flood.
    ///
    /// Put it on the same GameObject as the Animator (Unity only delivers events to components there).
    /// </summary>
    [DisallowMultipleComponent]
    public class SandboxAnimationEventSink : MonoBehaviour
    {
        [Tooltip("Log each absorbed event once, to confirm the baker saw the same ones.")]
        [SerializeField] private bool traceOnce;

        private readonly System.Collections.Generic.HashSet<string> traced = new();

        // Baked into hitbox windows by AttackBaker.
        public void EnableDamageColliders(string colliders) => Trace(nameof(EnableDamageColliders), colliders);
        public void DisableDamageColliders(string colliders) => Trace(nameof(DisableDamageColliders), colliders);

        // Baked into the per-frame turning window.
        public void CanRotate(int allowed) => Trace(nameof(CanRotate), allowed.ToString());

        // Cosmetic or not yet ported; harmless to swallow in the slice.
        public void EnableGameObject(string names) => Trace(nameof(EnableGameObject), names);
        public void DisableGameObject(string names) => Trace(nameof(DisableGameObject), names);
        public void CanBeStaggered() => Trace(nameof(CanBeStaggered), string.Empty);
        public void CannotBeStaggered() => Trace(nameof(CannotBeStaggered), string.Empty);
        public void ShakeCamera(int index) => Trace(nameof(ShakeCamera), index.ToString());
        public void SpawnAttack(string attack) => Trace(nameof(SpawnAttack), attack);
        public void SwitchAIState(string state) => Trace(nameof(SwitchAIState), state);
        public void DestroyTrackedProjectile() => Trace(nameof(DestroyTrackedProjectile), string.Empty);

        private void Trace(string method, string argument)
        {
            if (!traceOnce) return;

            string key = $"{method}:{argument}";
            if (!traced.Add(key)) return;

            Debug.Log($"[Sandbox] absorbed animation event {method}({argument}) — this is baked, not live.", this);
        }
    }
}
