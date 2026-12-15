using System;
using System.Collections.Generic;
using TW.Sandbox.Net;
using TW.Sandbox.Sim;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace TW.Sandbox.View
{
    [Serializable]
    public struct AttackClip
    {
        [Tooltip("Index into SandboxSimRunner's Attack Tables.")]
        public int attackId;
        public AnimationClip clip;
        public bool reversed;
    }

    /// <summary>
    /// Plays animation clips directly from the simulation via the Playables API, with the Animator
    /// Controller taken out of the loop entirely.
    ///
    /// Why not just drive the Controller: the Controller is a second state machine with its own
    /// transitions and blend trees, built for the old design where the Animator was the authority. In
    /// the new design the sim is the authority, so the two fight - force an attack, the root motion nudges
    /// the speed parameter, and a Controller transition drags the visual back to walk. The result is
    /// exactly what you saw: the hitbox swings while the mesh keeps walking.
    ///
    /// Here there is no second state machine. The sim says "attack 0, frame 12" and this plays that clip
    /// at 12/60 s; the sim says "moving at 3 m/s" and this blends idle to walk by speed. The clip time is
    /// the sim's tick, so the picture cannot drift from the hitboxes, and rollback rewinds the animation
    /// with the gameplay.
    ///
    /// Put it anywhere on the enemy prefab - it finds the Animator in itself, its children or its
    /// parents, so it does not matter whether the Animator sits on the root or on a nested model. The
    /// Animator's controller is ignored; it can stay assigned or be cleared.
    /// </summary>
    public class SandboxAnimationDriver : MonoBehaviour
    {
        [Header("Locomotion")]
        [SerializeField] private AnimationClip idleClip;
        [SerializeField] private AnimationClip walkClip;

        [Tooltip("Above this speed the enemy is 'walking' (full walk clip); below it, 'idle'. A single " +
                 "threshold, not a continuous blend, so a slightly noisy speed does not wobble the pose.")]
        [SerializeField] private float moveThreshold = 0.4f;

        [Tooltip("Seconds to ease between idle and walk when the enemy starts or stops moving.")]
        [SerializeField] private float locomotionBlend = 0.15f;

        [Header("Attacks")]
        [SerializeField] private AttackClip[] attacks = Array.Empty<AttackClip>();

        [Tooltip("Seconds to blend between locomotion and an attack.")]
        [SerializeField] private float blend = 0.08f;
        [Tooltip("Blend back to locomotion when the sim ends an attack. The live boss's attack states all " +
                 "exit with a 0.25 s transition, during which the clip keeps playing.")]
        [SerializeField] private float exitBlend = 0.25f;

        [Header("Diagnostics")]
        [Tooltip("Log the graph lifecycle and the locomotion clock. Turn on to chase an animation that " +
                 "keeps restarting: if BuildGraph logs over and over, the rig is being re-created every " +
                 "few frames and that is the real bug, upstream of the animation.")]
        [SerializeField] private bool logDiagnostics;

        private int buildCount;

        private Animator animator;
        private PlayableGraph graph;

        // 0 = locomotion, then one port per attack, ALL connected once in BuildGraph: switching attacks only
        // changes weights. Disconnecting and connecting a clip at runtime posed the rig wrong on the first
        // Evaluate after it - measured: hips ~1.6 m up for exactly one frame on 17 of 17 attack switches,
        // never otherwise. That one-frame pop was the boss "flicking" when it went from one move to another.
        private AnimationMixerPlayable topMixer;
        private AnimationMixerPlayable locoMixer;   // 0 = idle, 1 = walk

        private AnimationClipPlayable walkPlayable;
        private float walkLength;

        private readonly Dictionary<int, AnimationClipPlayable> attackPlayables = new();
        private readonly Dictionary<int, int> attackPorts = new();
        private readonly HashSet<int> reversedAttacks = new();

        /// <summary>True when no attack clips were assigned on the prefab, so the view should supply them.</summary>
        public bool NeedsAttackClips => attacks == null || attacks.Length == 0;

        /// <summary>
        /// Takes the attack clips from the runner's attack tables (id = the sim's attack id), so the prefab
        /// does not need a hand-kept list that silently goes stale when the table order changes.
        /// </summary>
        public void UseAttackClips(AttackClip[] clips)
        {
            attacks = clips ?? Array.Empty<AttackClip>();
            if (animator == null || !isActiveAndEnabled) return;
            if (graph.IsValid()) graph.Destroy();
            attackPlayables.Clear();
            attackPorts.Clear();
            reversedAttacks.Clear();
            connectedAttackId = -1;
            Ready = false;
            BuildGraph();
        }
        private int connectedAttackId = -1;

        private float attackWeight;
        private float walkBlend;

        public bool Ready { get; private set; }

        private void OnEnable()
        {
            // Find the real Animator wherever it is - on this object, a nested model, or a parent.
            animator = GetComponent<Animator>()
                       ?? GetComponentInChildren<Animator>()
                       ?? GetComponentInParent<Animator>();

            if (animator == null)
            {
                Debug.LogWarning("[Sandbox] SandboxAnimationDriver found no Animator to drive.", this);
                return;
            }

            BuildGraph();
        }

        private void OnDisable()
        {
            if (graph.IsValid()) graph.Destroy();
            attackPlayables.Clear();
            attackPorts.Clear();
            reversedAttacks.Clear();
            connectedAttackId = -1;
            Ready = false;
        }

        private void BuildGraph()
        {
            if (idleClip == null && walkClip == null && attacks.Length == 0)
            {
                Debug.LogWarning(
                    "[Sandbox] SandboxAnimationDriver has no clips assigned, so nothing will animate. " +
                    "Assign at least an idle clip.", this);
                return;
            }

            // Take the Controller out of the loop for real: otherwise Unity keeps evaluating it every
            // frame and two things write the same rig - the exact "one writer" rule, on the mesh this
            // time. With no controller there is no second state machine to disagree with the sim.
            animator.runtimeAnimatorController = null;

            graph = PlayableGraph.Create($"SandboxAnim:{name}");

            // Manual mode, but Evaluate(dt) advances the clips that are NOT paused. Locomotion clips
            // advance and loop on their own (seamless if the clip has Loop Time); only the attack is
            // paused and driven to an exact sim frame. Wrapping locomotion time by hand instead was what
            // reset the walk to frame 0 mid-stride and popped every cycle.
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);

            var output = AnimationPlayableOutput.Create(graph, "Animation", animator);

            var usable = new List<AttackClip>();
            var ids = new HashSet<int>();
            foreach (AttackClip entry in attacks)
                if (entry.clip != null && ids.Add(entry.attackId)) usable.Add(entry);

            topMixer = AnimationMixerPlayable.Create(graph, 1 + usable.Count);
            locoMixer = AnimationMixerPlayable.Create(graph, 2);

            ConnectClip(idleClip, locoMixer, 0);

            // Walk is distance-matched: its time comes from the sim's gait phase, not wall-clock, so the
            // stride tracks how far the enemy actually moved and the mesh agrees with the walk hurtbox.
            if (walkClip != null)
            {
                walkPlayable = AnimationClipPlayable.Create(graph, walkClip);
                walkPlayable.SetApplyFootIK(false);
                walkPlayable.Pause();
                walkLength = walkClip.length;
                graph.Connect(walkPlayable, 0, locoMixer, 1);
            }

            graph.Connect(locoMixer, 0, topMixer, 0);

            for (int i = 0; i < usable.Count; i++)
            {
                AttackClip entry = usable[i];
                var playable = AnimationClipPlayable.Create(graph, entry.clip);
                playable.SetApplyFootIK(false);
                playable.Pause(); // time is set by hand, never auto-advanced
                attackPlayables[entry.attackId] = playable;
                attackPorts[entry.attackId] = i + 1;
                graph.Connect(playable, 0, topMixer, i + 1);
                topMixer.SetInputWeight(i + 1, 0f);
                if (entry.reversed) reversedAttacks.Add(entry.attackId);
            }
            connectedAttackId = -1;

            locoMixer.SetInputWeight(0, 1f);
            locoMixer.SetInputWeight(1, 0f);
            topMixer.SetInputWeight(0, 1f);

            output.SetSourcePlayable(topMixer);
            Ready = true;

            buildCount++;
            if (logDiagnostics)
                Debug.Log($"[Sandbox] SandboxAnimationDriver.BuildGraph #{buildCount} on '{name}' at {Time.time:F2}s. " +
                          "If this repeats while walking, the rig is being destroyed and re-created - look there, " +
                          "not at the animation.", this);
        }

        private void ConnectClip(AnimationClip clip, AnimationMixerPlayable mixer, int port)
        {
            if (clip == null) return;

            // Locomotion plays and loops on its own; do NOT pause it. Seamless looping needs Loop Time
            // enabled on the clip's import settings - without it the clip clamps at its end and the walk
            // appears to freeze.
            var playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(false);
            graph.Connect(playable, 0, mixer, port);
        }

        /// <summary>
        /// Called once per rendered frame with the body's current sim state. speed is horizontal m/s;
        /// attackFrame is tick - AttackStartTick when attacking, or negative when not.
        /// </summary>
        public void Apply(float speed, float gaitPhase, int attackId, int attackFrame, int attackFrameCount, float deltaTime)
        {
            if (!Ready || !graph.IsValid()) return;

            bool attacking = attackId >= 0 && attackFrame >= 0 && attackFrameCount > 0
                             && attackPlayables.ContainsKey(attackId);

            // Ease between locomotion and attack rather than snapping, so the blend-in the Controller used
            // to give is not lost.
            float target = attacking ? 1f : 0f;
            float fade = attacking ? blend : exitBlend;
            float step = fade <= 0f ? 1f : deltaTime / fade;
            attackWeight = Mathf.MoveTowards(attackWeight, target, step);

            DriveLocomotion(speed, gaitPhase, deltaTime);
            if (attacking) DriveAttack(attackId, attackFrame, attackFrameCount);
            // Blending out: the clip runs on through its tail, like the source state of an Animator
            // transition, instead of freezing on the frame the sim let go of it.
            else if (attackWeight > 0f && connectedAttackId >= 0) AdvanceFadingAttack(deltaTime);

            topMixer.SetInputWeight(0, 1f - attackWeight);
            if (connectedAttackId >= 0) topMixer.SetInputWeight(attackPorts[connectedAttackId], attackWeight);

            // Advance by dt: the un-paused locomotion clips step forward and loop; the paused attack clip
            // holds at the frame we set.
            graph.Evaluate(deltaTime);
        }

        private void DriveLocomotion(float speed, float gaitPhase, float deltaTime)
        {
            // Distance-matched walk: the stride is exactly where the sim's gait phase says, so feet do
            // not slide and the mesh lines up with the gait hurtbox.
            if (walkPlayable.IsValid())
                walkPlayable.SetTime(Mathf.Repeat(gaitPhase, 1f) * walkLength);

            // Threshold the (noisy) speed to a binary walk/idle intent, then ease the blend toward it.
            // Blending continuously by the raw speed left the pose stuck at ~50/50 idle+walk, wobbling
            // as the speed jittered - which is the walk "flicker". Full walk while moving looks right.
            float target = speed > moveThreshold ? 1f : 0f;
            float step = locomotionBlend <= 0f ? 1f : deltaTime / locomotionBlend;
            walkBlend = Mathf.MoveTowards(walkBlend, target, step);

            locoMixer.SetInputWeight(0, 1f - walkBlend);
            locoMixer.SetInputWeight(1, walkBlend);
        }

        private void AdvanceFadingAttack(float deltaTime)
        {
            AnimationClipPlayable playable = attackPlayables[connectedAttackId];
            float clipLength = playable.GetAnimationClip().length;
            double step = reversedAttacks.Contains(connectedAttackId) ? -deltaTime : deltaTime;
            playable.SetTime(System.Math.Clamp(playable.GetTime() + step, 0.0, clipLength));
        }

        private void DriveAttack(int attackId, int frame, int frameCount)
        {
            if (connectedAttackId != attackId)
            {
                // A new move cuts the old one (the live CrossFade(name, 0)): weights only, no reconnect.
                if (connectedAttackId >= 0) topMixer.SetInputWeight(attackPorts[connectedAttackId], 0f);
                connectedAttackId = attackId;
            }

            // The attack's time IS the sim frame, so the clip cannot drift from the baked hitboxes.
            AnimationClipPlayable playable = attackPlayables[attackId];
            float clipLength = playable.GetAnimationClip().length;
            double time = frameCount <= 1 ? 0.0 : (double)frame / frameCount * clipLength;
            if (reversedAttacks.Contains(attackId)) time = clipLength - time;
            playable.SetTime(time);
        }

    }
}
