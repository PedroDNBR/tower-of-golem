using System;
using System.Collections.Generic;
using UnityEngine;

namespace TW.Sandbox.View
{
    /// <summary>
    /// The view-side stand-in for the live EnableDisableObjectsAnimator. The live boss switches its spell
    /// glows, sword particles and the sword itself on and off from animation events; under the sim the clips
    /// are posed by time (SandboxAnimationDriver), so events never fire. Instead, every frame, this replays
    /// the attack clip's EnableGameObject / DisableGameObject events up to the current sim frame on top of
    /// the prefab's own defaults - a pure function of (attack, frame), so rollback rewinds it too.
    ///
    /// Weapon entries ignore the events and follow the sim's Unarmed flag: the sword is gone exactly while
    /// the simulation says the boss is without it, whichever clip is playing (or none).
    /// </summary>
    public class SandboxEventObjects : MonoBehaviour
    {
        [Serializable]
        public struct Entry
        {
            [Tooltip("The name the animation events use (the live EnableDisableObjectsAnimator key).")]
            public string name;
            public GameObject target;
            [Tooltip("Shown exactly while the sim says the enemy is armed, instead of following the events.")]
            public bool weapon;
        }

        [SerializeField] private Entry[] entries = Array.Empty<Entry>();
        [SerializeField] private string enableEvent = "EnableGameObject";
        [SerializeField] private string disableEvent = "DisableGameObject";

        private bool[] defaults;
        private readonly Dictionary<AnimationClip, AnimationEvent[]> sortedEvents = new();
        private bool[] state;

        public void Configure(Entry[] newEntries)
        {
            entries = newEntries ?? Array.Empty<Entry>();
            defaults = null;
        }

        private void CaptureDefaults()
        {
            defaults = new bool[entries.Length];
            state = new bool[entries.Length];
            for (int i = 0; i < entries.Length; i++)
                defaults[i] = entries[i].target != null && entries[i].target.activeSelf;
        }

        /// <summary>
        /// clip null = no attack playing (defaults). clipTime is in clip seconds, already flipped for a
        /// reversed clip; events are read in clip time, so a reversed clip replays them from the end.
        /// </summary>
        public void Apply(AnimationClip clip, bool reversed, float clipTime, bool unarmed)
        {
            if (defaults == null || defaults.Length != entries.Length) CaptureDefaults();

            for (int i = 0; i < entries.Length; i++) state[i] = defaults[i];

            if (clip != null)
            {
                foreach (AnimationEvent evt in EventsOf(clip))
                {
                    bool passed = reversed ? evt.time >= clipTime : evt.time <= clipTime;
                    if (!passed) continue;

                    bool enable = evt.functionName == enableEvent;
                    if (!enable && evt.functionName != disableEvent) continue;
                    // Played backwards, an Enable is undone rather than done.
                    bool active = reversed ? !enable : enable;

                    foreach (string raw in evt.stringParameter.Split(','))
                    {
                        string key = raw.Trim();
                        for (int i = 0; i < entries.Length; i++)
                            if (entries[i].name == key) state[i] = active;
                    }
                }
            }

            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].target == null) continue;
                bool active = entries[i].weapon ? !unarmed : state[i];
                if (entries[i].target.activeSelf != active) entries[i].target.SetActive(active);
            }
        }

        private AnimationEvent[] EventsOf(AnimationClip clip)
        {
            if (sortedEvents.TryGetValue(clip, out AnimationEvent[] events)) return events;
            events = clip.events;
            Array.Sort(events, (a, b) => a.time.CompareTo(b.time));
            sortedEvents[clip] = events;
            return events;
        }
    }
}
