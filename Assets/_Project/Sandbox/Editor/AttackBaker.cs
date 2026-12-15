using System.Collections.Generic;
using System.IO;
using TW.Sandbox.Net;
using TW.Sandbox.Sim;
using UnityEditor;
using UnityEngine;

namespace TW.Sandbox.EditorTools
{
    /// <summary>
    /// Samples an attack animation at the sim tick rate and writes the hitbox positions to an
    /// <see cref="AttackTableAsset"/>, fighting-game style.
    ///
    /// Why this exists: the Animator is not deterministic (blending, root motion, float time), so the
    /// sim must never read a bone. After baking, a hitbox is "attack A, tick 12 -> sphere here" -
    /// identical on every machine, and the Animator is free to be purely cosmetic.
    ///
    /// Window: TW > Sandbox > Attack Baker.
    /// </summary>
    public class AttackBaker : EditorWindow
    {
        [SerializeField] private GameObject rigPrefab;
        [SerializeField] private AnimationClip clip;
        [SerializeField] private string outputFolder = "Assets/_Project/Sandbox/Baked";

        [Tooltip("Animation event functions that turn a hitbox on/off. Matches EnemyAttackEnableColliders.")]
        [SerializeField] private string enableEvent = "EnableDamageColliders";
        [SerializeField] private string disableEvent = "DisableDamageColliders";

        [Tooltip("Animation event that opens/closes the turning window. Matches AnimatorController.CanRotate.")]
        [SerializeField] private string canRotateEvent = "CanRotate";

        [Tooltip("Animation events that toggle whether the attacker can be STAGGERED (interrupted). Match " +
                 "ChangeHealthValuesAnimator.CanBeStaggered / CannotBeStaggered. Starts staggerable, like " +
                 "the live EnemyHealth.canBeStaggerd default; the committed swing usually turns it off.")]
        [SerializeField] private string staggerEnableEvent = "CanBeStaggered";
        [SerializeField] private string staggerDisableEvent = "CannotBeStaggered";

        [Tooltip("Animation event that throws a projectile. Matches EnemyAttackSpawner.SpawnAttack; its " +
                 "string parameter is the AttackData name, whose 'origin' transform is sampled for the " +
                 "muzzle position and direction at that frame.")]
        [SerializeField] private string spawnEvent = "SpawnAttack";

        [Tooltip("Which sim projectile every SpawnAttack in THIS clip throws (a clip is usually one throw). " +
                 "Sword sticks into whatever it hits, like the boss's thrown blade.")]
        [SerializeField] private ProjectileKind spawnKind = ProjectileKind.Sword;

        // The weapon leaving and returning: DisableGameObject / EnableGameObject on this object, and the
        // DestroyTrackedProjectile recall. Baked as frames so the sim knows when the boss is unarmed.
        [SerializeField] private string weaponObject = "SwordMesh";

        // Batch-only: play the clip backwards (an Animator state at speed -1, like the live LeftSidewayDodge
        // reusing the SidewayDodge clip), and name the asset / state other than after the clip.
        private bool reversed;
        private string assetNameOverride;
        private string stateNameOverride;
        [SerializeField] private string hideObjectEvent = "DisableGameObject";
        [SerializeField] private string showObjectEvent = "EnableGameObject";
        [SerializeField] private string recallEvent = "DestroyTrackedProjectile";

        [Tooltip("0 = derive the count from the shape, so a long thin blade gets enough spheres to be " +
                 "covered without gaps. Set a number only to force it.")]
        [SerializeField] private int spheresPerCollider;

        [Tooltip("Fattens every hitbox sphere. 1 = exactly the collider, 1.2 = 20% more forgiving.")]
        [Range(0.5f, 2f)]
        [SerializeField] private float radiusScale = 1f;

        [Tooltip("Macro speed for the whole attack, baked in. 1 = the clip's authored duration. 2 = twice " +
                 "as fast (half the ticks), 0.5 = half speed. Hitboxes and the animation both scale, so " +
                 "they stay in sync - no need to re-time the clip in Blender for a rough pass.")]
        [Range(0.25f, 3f)]
        [SerializeField] private float playbackSpeed = 1f;

        [Tooltip("Also bake the attacker's BODY per frame, so its hurtbox follows the lunge instead of " +
                 "sitting in its idle pose. Uses the same body colliders as the Hurtbox Baker.")]
        [SerializeField] private bool bakeBodyHurtbox = true;

        [Tooltip("Layer holding the body colliders. In this project: Hitbox.")]
        [SerializeField] private string hurtboxLayer = "Hitbox";

        [Tooltip("Fattens every hurtbox sphere. 1 = exactly the collider, 1.2 = 20% more forgiving.")]
        [Range(0.5f, 2f)]
        [SerializeField] private float hurtboxRadiusScale = 1f;

        private Vector2 scroll;
        private string status = "";

        [MenuItem("TW/Sandbox/Attack Baker")]
        public static void Open() => GetWindow<AttackBaker>("Attack Baker");

        /// <summary>
        /// Bakes one clip with the window's defaults plus these settings, without opening the window. Used by
        /// batch bakes (the FireGuardian moveset) so every clip of a rig is baked the same way, reproducibly.
        /// </summary>
        public static string BakeClip(GameObject rig, AnimationClip clip, ProjectileKind spawnKind,
            float playbackSpeed = 1f, string outputFolder = null, bool reversed = false,
            string assetName = null, string stateName = null)
        {
            var baker = CreateInstance<AttackBaker>();
            try
            {
                baker.rigPrefab = rig;
                baker.clip = clip;
                baker.spawnKind = spawnKind;
                baker.playbackSpeed = playbackSpeed;
                baker.reversed = reversed;
                baker.assetNameOverride = assetName;
                baker.stateNameOverride = stateName;
                if (!string.IsNullOrEmpty(outputFolder)) baker.outputFolder = outputFolder;
                return baker.Bake();
            }
            finally
            {
                DestroyImmediate(baker);
            }
        }

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);

            EditorGUILayout.HelpBox(
                "Samples the clip at SimConfig.TicksPerSecond and records every damage collider's " +
                "position relative to the rig root, plus root motion. The sim reads the table instead " +
                "of the Animator, so boss attacks become deterministic and client-predictable.",
                MessageType.Info);

            rigPrefab = (GameObject)EditorGUILayout.ObjectField("Rig prefab (boss)", rigPrefab, typeof(GameObject), false);
            clip = (AnimationClip)EditorGUILayout.ObjectField("Attack clip", clip, typeof(AnimationClip), false);

            enableEvent = EditorGUILayout.TextField("Enable event", enableEvent);
            disableEvent = EditorGUILayout.TextField("Disable event", disableEvent);
            canRotateEvent = EditorGUILayout.TextField("Can-rotate event", canRotateEvent);
            staggerEnableEvent = EditorGUILayout.TextField("Stagger-enable event", staggerEnableEvent);
            staggerDisableEvent = EditorGUILayout.TextField("Stagger-disable event", staggerDisableEvent);
            spawnEvent = EditorGUILayout.TextField("Spawn event", spawnEvent);
            spawnKind = (ProjectileKind)EditorGUILayout.EnumPopup("Spawn projectile kind", spawnKind);
            weaponObject = EditorGUILayout.TextField("Weapon object (unarmed)", weaponObject);
            spheresPerCollider = Mathf.Max(0, EditorGUILayout.IntField("Spheres per collider (0 = auto)", spheresPerCollider));
            radiusScale = EditorGUILayout.Slider("Radius scale", radiusScale, 0.5f, 2f);
            playbackSpeed = EditorGUILayout.Slider("Playback speed", playbackSpeed, 0.25f, 3f);
            bakeBodyHurtbox = EditorGUILayout.Toggle("Bake body hurtbox per frame", bakeBodyHurtbox);
            if (bakeBodyHurtbox) hurtboxLayer = EditorGUILayout.TextField("Body (hurtbox) layer", hurtboxLayer);
            if (bakeBodyHurtbox) hurtboxRadiusScale = EditorGUILayout.Slider("Hurtbox Radius scale", hurtboxRadiusScale, 0.5f, 2f);
            outputFolder = EditorGUILayout.TextField("Output folder", outputFolder);

            EditorGUILayout.Space();

            using (new EditorGUI.DisabledScope(rigPrefab == null || clip == null))
            {
                if (GUILayout.Button("Bake", GUILayout.Height(30))) status = Bake();
            }

            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.None);

            EditorGUILayout.EndScrollView();
        }

        private string Bake()
        {
            GameObject instance = Instantiate(rigPrefab);
            instance.hideFlags = HideFlags.HideAndDontSave;

            try
            {
                return BakeInstance(instance);
            }
            finally
            {
                // AnimationMode leaves the scene posed; always tear it down or the editor stays weird.
                if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
                DestroyImmediate(instance);
            }
        }

        private string BakeInstance(GameObject instance)
        {
            var colliderComponent = instance.GetComponentInChildren<TW.EnemyAttackEnableColliders>();
            List<NamedCollider> hitboxes = CollectHitboxes(instance, colliderComponent);

            if (hitboxes.Count == 0)
                return "No damage colliders found. Expected an EnemyAttackEnableColliders on the rig.";

            // Sampling must target the object that OWNS the Animator. On a prefab that wraps an imported
            // FBX, the Animator sits on the nested model, not on the wrapper - and sampling the wrapper
            // silently poses nothing, so every frame records the bind pose. That reads as "the hitboxes
            // are stuck in T-pose", which is a bake failure wearing the mask of a gameplay bug.
            Animator animator = instance.GetComponentInChildren<Animator>();
            if (animator == null)
                return "No Animator found on the prefab or its children. Sampling needs one to pose the rig.";

            GameObject sampleTarget = animator.gameObject;

            // Stand the rig at the origin, upright, on the ground, so "world position" during sampling
            // is already the ground-referenced frame the sim uses. Without this, whatever transform the
            // prefab happened to carry (offset, rotation, import scale) would leak into every offset.
            Transform root = animator.transform;
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;

            int ticksPerSecond = SimConfig.TicksPerSecond;

            // playbackSpeed compresses (or stretches) the whole clip into fewer (or more) sim ticks. One
            // clip-second maps to this many baked frames; every clip-time <-> frame conversion below uses
            // it, so hitbox windows, root motion and rotation windows all scale together and stay in sync
            // with the animation (the driver stretches the clip over the same frame count).
            float framesPerClipSecond = ticksPerSecond / Mathf.Max(0.05f, playbackSpeed);
            int frameCount = Mathf.Max(1, Mathf.CeilToInt(clip.length * framesPerClipSecond));

            // The animation events already say when each hitbox is live; no need to re-author it.
            Dictionary<string, List<Window>> windows = ReadEventWindows(framesPerClipSecond);

            // Projectiles thrown mid-swing (the boss's sword), from the SpawnAttack events. The muzzle
            // offset + direction are sampled from the AttackData.origin transform inside the frame loop.
            List<SpawnBake> spawns = ReadSpawnEvents(instance, framesPerClipSecond, frameCount);
            var spawnFrames = new int[spawns.Count];
            var spawnKinds = new int[spawns.Count];
            var spawnOffsets = new long[spawns.Count * 3];
            var spawnDirs = new long[spawns.Count * 3];
            for (int i = 0; i < spawns.Count; i++)
            {
                spawnFrames[i] = spawns[i].Frame;
                spawnKinds[i] = (int)spawns[i].Kind;
            }

            var spheres = BuildSpheres(hitboxes);

            var radii = new long[spheres.Count];
            var offsets = new long[frameCount * spheres.Count * 3];
            var live = new bool[frameCount * spheres.Count];
            var rootDelta = new long[frameCount * 3];
            var canRotate = ReadRotationWindows(frameCount, framesPerClipSecond);
            var canStagger = ReadStaggerWindows(frameCount, framesPerClipSecond);
            var names = new string[spheres.Count];

            var damages = new long[spheres.Count];
            for (int s = 0; s < spheres.Count; s++)
            {
                radii[s] = Fix64.FromFloat(spheres[s].Radius).Raw;
                names[s] = spheres[s].Name;
                damages[s] = Fix64.FromFloat(ColliderDamage(spheres[s].Source)).Raw;
            }

            (int disarmFrame, int recallFrame, int rearmFrame) = ReadWeaponFrames(framesPerClipSecond, frameCount);

            // The attacker's body, sampled per frame the same way, so the hurtbox follows the swing.
            List<SphereDef> bodySpheres = bakeBodyHurtbox ? BuildBodySpheres(instance) : new List<SphereDef>();
            var hurtboxRadii = new long[bodySpheres.Count];
            var hurtboxOffsets = new long[frameCount * bodySpheres.Count * 3];
            for (int s = 0; s < bodySpheres.Count; s++)
                hurtboxRadii[s] = Fix64.FromFloat(bodySpheres[s].Radius).Raw;

            AnimationMode.StartAnimationMode();

            Vector3 previousRoot = Vector3.zero;

            for (int frame = 0; frame < frameCount; frame++)
            {
                float time = Mathf.Min(frame / framesPerClipSecond, clip.length);
                // Event windows are read in clip time; a reversed bake is only used for event-less clips
                // (the sideways dodge), so only the pose sampling needs flipping.
                if (reversed) time = clip.length - time;

                AnimationMode.BeginSampling();
                AnimationMode.SampleAnimationClip(sampleTarget, clip, time);
                AnimationMode.EndSampling();

                // Yaw only, never the full transform: the root's pitch/roll and - crucially - its import
                // SCALE must not corrupt the offsets. An FBX humanoid often carries scale in its
                // hierarchy, and InverseTransformPoint would silently divide every metre by it.
                Vector3 rootPos = root.position;
                Quaternion yaw = Quaternion.Euler(0f, root.eulerAngles.y, 0f);
                Quaternion inverseYaw = Quaternion.Inverse(yaw);

                Vector3 delta = frame == 0 ? Vector3.zero : rootPos - previousRoot;
                previousRoot = rootPos;
                WriteVector(rootDelta, frame, inverseYaw * delta);

                for (int s = 0; s < spheres.Count; s++)
                {
                    SphereDef sphere = spheres[s];

                    // World position of the sample point, in metres, scale included correctly.
                    Vector3 world = sphere.Source.transform.TransformPoint(sphere.LocalOnCollider);

                    // Horizontal offset relative to the root, de-rotated by yaw. Height is kept absolute
                    // to the ground, so it does not matter whether the rig root sits at the feet or the
                    // hips - the sim always places hitboxes from the enemy's foot point.
                    Vector3 flat = world - rootPos;
                    flat.y = 0f;
                    Vector3 local = inverseYaw * flat;
                    local.y = world.y - SimConfig.GroundY.ToFloat();

                    int index = frame * spheres.Count + s;
                    WriteVector(offsets, index, local);
                    live[index] = IsLive(windows, sphere.ColliderName, frame);
                }

                // Same foot-referenced, yaw-aligned frame for the body spheres.
                for (int s = 0; s < bodySpheres.Count; s++)
                {
                    Vector3 world = bodySpheres[s].Source.transform.TransformPoint(bodySpheres[s].LocalOnCollider);
                    Vector3 flat = world - rootPos;
                    flat.y = 0f;
                    Vector3 local = inverseYaw * flat;
                    local.y = world.y - SimConfig.GroundY.ToFloat();

                    WriteVector(hurtboxOffsets, frame * bodySpheres.Count + s, local);
                }

                // Muzzle position + launch direction for any projectile thrown on this frame, in the same
                // foot-referenced, yaw-aligned frame the hitboxes use. The sim re-applies the attacker's
                // facing, so this is what the boss throws from wherever it happens to be standing.
                for (int i = 0; i < spawns.Count; i++)
                {
                    if (spawns[i].Frame != frame || spawns[i].Origin == null) continue;

                    Vector3 originPos = spawns[i].Origin.position;
                    Vector3 flatOrigin = originPos - rootPos;
                    flatOrigin.y = 0f;
                    Vector3 localOrigin = inverseYaw * flatOrigin;
                    localOrigin.y = originPos.y - SimConfig.GroundY.ToFloat();
                    WriteVector(spawnOffsets, i, localOrigin);

                    WriteVector(spawnDirs, i, inverseYaw * spawns[i].Origin.forward);
                }
            }

            AnimationMode.StopAnimationMode();

            // If nothing moved across the whole clip, sampling did not pose the rig and every frame is
            // the bind pose. Writing that asset would look like working hitboxes stuck in T-pose, so it
            // is reported as the failure it is.
            float travel = LargestSampleMovement(offsets, frameCount, spheres.Count);
            if (travel < 0.001f)
            {
                return $"BAKE FAILED: the pose never changed across {frameCount} frames — the hitboxes " +
                       $"would sit in bind pose.\nSampled '{sampleTarget.name}' " +
                       $"({(animator.isHuman ? "humanoid" : "generic")} rig" +
                       $"{(animator.avatar == null ? ", NO AVATAR ASSIGNED" : "")}).\n" +
                       "Check that the clip belongs to this rig and that the Avatar is set on the Animator.";
            }

            string result = WriteAsset(frameCount, spheres.Count, names, radii, offsets, live, rootDelta, canRotate,
                bodySpheres.Count, hurtboxRadii, hurtboxOffsets,
                spawnFrames, spawnKinds, spawnOffsets, spawnDirs, canStagger,
                damages, disarmFrame, recallFrame, rearmFrame);

            string bodyNote = bodySpheres.Count > 0
                ? $" Body hurtbox: {bodySpheres.Count} spheres, per frame."
                : " No body hurtbox baked.";

            int unmatched = 0;
            foreach (SpawnBake spawn in spawns) if (spawn.Origin == null) unmatched++;
            string spawnNote = spawns.Count > 0
                ? $" Spawns: {spawns.Count} {spawnKind} projectile(s)" +
                  (unmatched > 0 ? $" — WARNING: {unmatched} had no matching EnemyAttackSpawner origin (spawns from the foot, facing forward)." : ".")
                : "";
            return $"{result}Hitboxes travel {travel:F2} m across the clip.{bodyNote}{spawnNote}";
        }

        /// <summary>Body colliders on the hurtbox layer (or carrying ShouldReceiveDamage), as spheres.</summary>
        private List<SphereDef> BuildBodySpheres(GameObject instance)
        {
            var result = new List<SphereDef>();
            int layer = LayerMask.NameToLayer(hurtboxLayer);

            foreach (Collider collider in instance.GetComponentsInChildren<Collider>(true))
            {
                bool onLayer = layer >= 0 && collider.gameObject.layer == layer;
                bool marked = collider.GetComponent<ShouldReceiveDamage>() != null;
                if ((!onLayer && !marked) || !ColliderSpheres.IsPrimitive(collider)) continue;

                int index = 0;
                foreach ((Vector3 world, float radius) in ColliderSpheres.Approximate(collider, hurtboxRadiusScale, 1, 0))
                {
                    result.Add(new SphereDef
                    {
                        Name = $"{collider.name}#{index}",
                        ColliderName = collider.name,
                        Source = collider,
                        LocalOnCollider = collider.transform.InverseTransformPoint(world),
                        Radius = radius,
                    });
                    index++;
                }
            }

            return result;
        }

        /// <summary>Furthest any single sphere moves from its first frame; ~0 means sampling did nothing.</summary>
        private static float LargestSampleMovement(long[] offsets, int frameCount, int sphereCount)
        {
            float largest = 0f;

            for (int s = 0; s < sphereCount; s++)
            {
                Vector3 first = ReadVector(offsets, s);

                for (int frame = 1; frame < frameCount; frame++)
                {
                    Vector3 here = ReadVector(offsets, frame * sphereCount + s);
                    largest = Mathf.Max(largest, Vector3.Distance(first, here));
                }
            }

            return largest;
        }

        private static Vector3 ReadVector(long[] source, int index) => new Vector3(
            Fix64.FromRaw(source[index * 3 + 0]).ToFloat(),
            Fix64.FromRaw(source[index * 3 + 1]).ToFloat(),
            Fix64.FromRaw(source[index * 3 + 2]).ToFloat());

        private static void WriteVector(long[] target, int index, Vector3 value)
        {
            target[index * 3 + 0] = Fix64.FromFloat(value.x).Raw;
            target[index * 3 + 1] = Fix64.FromFloat(value.y).Raw;
            target[index * 3 + 2] = Fix64.FromFloat(value.z).Raw;
        }

        private List<NamedCollider> CollectHitboxes(GameObject instance, TW.EnemyAttackEnableColliders component)
        {
            var found = new List<NamedCollider>();
            if (component == null) return found;

            // The names come straight from the list the animation events already reference.
            SerializedObject so = new SerializedObject(component);
            SerializedProperty list = so.FindProperty("colliders");

            for (int i = 0; i < list.arraySize; i++)
            {
                SerializedProperty element = list.GetArrayElementAtIndex(i);
                string colliderName = element.FindPropertyRelative("colliderName").stringValue;
                var collider = element.FindPropertyRelative("collider").objectReferenceValue as Collider;

                if (collider != null) found.Add(new NamedCollider { Name = colliderName, Collider = collider });
            }

            return found;
        }

        /// <summary>
        /// The sim is sphere-only, so each box/capsule blade is approximated by a few spheres along its
        /// longest axis. This is what fighting games do anyway, and it is far cheaper than a real
        /// box test.
        /// </summary>
        private List<SphereDef> BuildSpheres(List<NamedCollider> hitboxes)
        {
            var spheres = new List<SphereDef>();

            foreach (NamedCollider hitbox in hitboxes)
            {
                int index = 0;

                foreach ((Vector3 world, float radius) in
                         ColliderSpheres.Approximate(hitbox.Collider, radiusScale, 1, spheresPerCollider))
                {
                    // Keep the sample in the collider's local space; the bake loop re-evaluates it every
                    // frame as the bone moves.
                    spheres.Add(new SphereDef
                    {
                        Name = $"{hitbox.Name}#{index}",
                        ColliderName = hitbox.Name,
                        Source = hitbox.Collider,
                        LocalOnCollider = hitbox.Collider.transform.InverseTransformPoint(world),
                        Radius = radius,
                    });
                    index++;
                }
            }

            return spheres;
        }



        /// <summary>
        /// Turns the CanRotate events into a per-frame flag. Starts allowed, matching the live
        /// AnimatorController's `canRotate = true` default, and each event flips it from its own time on.
        /// </summary>
        private bool[] ReadRotationWindows(int frameCount, float framesPerClipSecond)
        {
            var flags = new bool[frameCount];
            var toggles = new List<(int frame, bool allowed)>();

            foreach (AnimationEvent evt in clip.events)
            {
                if (evt.functionName != canRotateEvent) continue;
                toggles.Add((Mathf.RoundToInt(evt.time * framesPerClipSecond), evt.intParameter == 1));
            }

            toggles.Sort((a, b) => a.frame.CompareTo(b.frame));

            bool allowed = true;
            int next = 0;

            for (int frame = 0; frame < frameCount; frame++)
            {
                while (next < toggles.Count && toggles[next].frame <= frame)
                {
                    allowed = toggles[next].allowed;
                    next++;
                }
                flags[frame] = allowed;
            }

            return flags;
        }

        /// <summary>
        /// Turns the CanBeStaggered / CannotBeStaggered events into a per-frame "may be interrupted" flag.
        /// Starts true, matching the live EnemyHealth.canBeStaggerd default; each event flips it from its
        /// own time on. Same shape as ReadRotationWindows, just two named events instead of one with a param.
        /// </summary>
        private bool[] ReadStaggerWindows(int frameCount, float framesPerClipSecond)
        {
            var flags = new bool[frameCount];
            var toggles = new List<(int frame, bool allowed)>();

            foreach (AnimationEvent evt in clip.events)
            {
                bool enable = evt.functionName == staggerEnableEvent;
                bool disable = evt.functionName == staggerDisableEvent;
                if (!enable && !disable) continue;
                toggles.Add((Mathf.RoundToInt(evt.time * framesPerClipSecond), enable));
            }

            toggles.Sort((a, b) => a.frame.CompareTo(b.frame));

            bool allowed = true;
            int next = 0;

            for (int frame = 0; frame < frameCount; frame++)
            {
                while (next < toggles.Count && toggles[next].frame <= frame)
                {
                    allowed = toggles[next].allowed;
                    next++;
                }
                flags[frame] = allowed;
            }

            return flags;
        }

        private Dictionary<string, List<Window>> ReadEventWindows(float framesPerClipSecond)
        {
            var windows = new Dictionary<string, List<Window>>();

            // The live component just switches the collider on and off, so a second Enable while it is on
            // (or a Disable while off) does nothing. The old pairing opened a fresh window per Enable and
            // closed only the newest, which left a doubled-up Enable (RotatingSlashCloseRange,
            // DownToUpSlash) live until the end of the clip. Walk the events in time order instead.
            var events = new List<AnimationEvent>(clip.events);
            events.Sort((x, y) => x.time.CompareTo(y.time));

            foreach (AnimationEvent evt in events)
            {
                bool enable = evt.functionName == enableEvent;
                bool disable = evt.functionName == disableEvent;
                if (!enable && !disable) continue;

                int tick = Mathf.RoundToInt(evt.time * framesPerClipSecond);

                // The events carry comma separated names, same as EnemyAttackEnableColliders expects.
                foreach (string raw in evt.stringParameter.Split(','))
                {
                    string colliderName = raw.Trim();
                    if (colliderName.Length == 0) continue;

                    if (!windows.TryGetValue(colliderName, out List<Window> list))
                    {
                        list = new List<Window>();
                        windows[colliderName] = list;
                    }

                    bool isOn = list.Count > 0 && list[list.Count - 1].To == int.MaxValue;
                    if (enable && !isOn) list.Add(new Window { From = tick, To = int.MaxValue });
                    else if (disable && isOn) list[list.Count - 1] = new Window { From = list[list.Count - 1].From, To = tick };
                }
            }

            return windows;
        }

        /// <summary>
        /// Reads the SpawnAttack animation events and pairs each with its muzzle. The event's string
        /// parameter is the AttackData name (the live EnemyAttackSpawner keys on it); its 'origin' transform
        /// on the rig is where the projectile leaves. The origin is activated so AnimationMode poses it, and
        /// the caller samples its position/forward at the event frame. Every spawn in one clip uses the one
        /// spawnKind picked in the window (a clip is normally a single throw).
        /// </summary>
        private List<SpawnBake> ReadSpawnEvents(GameObject instance, float framesPerClipSecond, int frameCount)
        {
            var result = new List<SpawnBake>();
            if (string.IsNullOrEmpty(spawnEvent)) return result;

            var origins = new Dictionary<string, Transform>();
            var spawner = instance.GetComponentInChildren<TW.EnemyAttackSpawner>(true);
            if (spawner != null)
            {
                var so = new SerializedObject(spawner);
                SerializedProperty list = so.FindProperty("attackAttackDataList");
                for (int i = 0; list != null && i < list.arraySize; i++)
                {
                    SerializedProperty element = list.GetArrayElementAtIndex(i);
                    string attackName = element.FindPropertyRelative("attackName").stringValue;
                    var origin = element.FindPropertyRelative("origin").objectReferenceValue as Transform;
                    if (!string.IsNullOrEmpty(attackName) && origin != null) origins[attackName] = origin;
                }
            }

            foreach (AnimationEvent evt in clip.events)
            {
                if (evt.functionName != spawnEvent) continue;

                string spawnName = evt.stringParameter?.Trim();
                origins.TryGetValue(spawnName ?? "", out Transform origin);
                if (origin != null) origin.gameObject.SetActive(true); // so sampling poses the muzzle

                int frame = Mathf.Clamp(Mathf.RoundToInt(evt.time * framesPerClipSecond), 0, frameCount - 1);
                result.Add(new SpawnBake { Frame = frame, Name = spawnName, Kind = spawnKind, Origin = origin });
            }

            return result;
        }

        /// <summary>The damage the live collider deals (its DealDamageWhenTrigger), or 0 if it has none.</summary>
        private static float ColliderDamage(Collider collider)
        {
            if (collider == null) return 0f;
            var dealer = collider.GetComponent<TW.DealDamageWhenTrigger>();
            if (dealer == null) return 0f;
            SerializedProperty damage = new SerializedObject(dealer).FindProperty("damage");
            return damage != null ? damage.floatValue : 0f;
        }

        /// <summary>
        /// First frame the weapon object is hidden, the recall, and the first frame it is shown again after
        /// being hidden. -1 for whichever this clip does not do. RecoverWeapon only shows it, so its rearm is
        /// still baked (from a hidden-by-an-earlier-clip weapon).
        /// </summary>
        private (int disarm, int recall, int rearm) ReadWeaponFrames(float framesPerClipSecond, int frameCount)
        {
            int disarm = -1, recall = -1, rearm = -1;
            var events = new List<AnimationEvent>(clip.events);
            events.Sort((x, y) => x.time.CompareTo(y.time));

            foreach (AnimationEvent evt in events)
            {
                int frame = Mathf.Clamp(Mathf.RoundToInt(evt.time * framesPerClipSecond), 0, frameCount - 1);
                bool onWeapon = !string.IsNullOrEmpty(weaponObject) && evt.stringParameter?.Trim() == weaponObject;

                if (onWeapon && evt.functionName == hideObjectEvent && disarm < 0) disarm = frame;
                else if (onWeapon && evt.functionName == showObjectEvent && rearm < 0) rearm = frame;
                else if (evt.functionName == recallEvent && recall < 0) recall = frame;
            }

            return (disarm, recall, rearm);
        }

        private static bool IsLive(Dictionary<string, List<Window>> windows, string colliderName, int frame)
        {
            if (!windows.TryGetValue(colliderName, out List<Window> list)) return false;

            foreach (Window window in list)
                if (frame >= window.From && frame < window.To) return true;

            return false;
        }

        private string WriteAsset(
            int frameCount, int sphereCount, string[] names,
            long[] radii, long[] offsets, bool[] live, long[] rootDelta, bool[] canRotate,
            int hurtboxSphereCount, long[] hurtboxRadii, long[] hurtboxOffsets,
            int[] spawnFrames, int[] spawnKinds, long[] spawnOffsets, long[] spawnDirs, bool[] canStagger,
            long[] damages, int disarmFrame, int recallFrame, int rearmFrame)
        {
            if (!Directory.Exists(outputFolder)) Directory.CreateDirectory(outputFolder);

            string baseName = string.IsNullOrEmpty(assetNameOverride) ? clip.name : assetNameOverride;
            string path = Path.Combine(outputFolder, $"Attack_{baseName}.asset").Replace('\\', '/');

            AttackTableAsset asset = AssetDatabase.LoadAssetAtPath<AttackTableAsset>(path);
            bool isNew = asset == null;
            if (isNew) asset = CreateInstance<AttackTableAsset>();

            asset.sourceClip = clip;

            // Default the animation name to the clip's, but never stomp a manual edit on a rebake.
            if (!string.IsNullOrEmpty(stateNameOverride)) asset.stateName = stateNameOverride;
            else if (string.IsNullOrEmpty(asset.stateName)) asset.stateName = clip.name;
            asset.reversed = reversed;

            asset.ticksPerSecond = SimConfig.TicksPerSecond;
            asset.frameCount = frameCount;
            asset.sphereCount = sphereCount;
            asset.sphereNames = names;
            asset.radii = radii;
            asset.offsets = offsets;
            asset.live = live;
            asset.rootDelta = rootDelta;
            asset.canRotate = canRotate;
            asset.canStagger = canStagger;
            asset.hurtboxSphereCount = hurtboxSphereCount;
            asset.hurtboxRadii = hurtboxRadii;
            asset.hurtboxOffsets = hurtboxOffsets;
            asset.spawnFrames = spawnFrames;
            asset.spawnKinds = spawnKinds;
            asset.spawnOffsets = spawnOffsets;
            asset.spawnDirs = spawnDirs;
            asset.damages = damages;
            asset.disarmFrame = disarmFrame;
            asset.recallFrame = recallFrame;
            asset.rearmFrame = rearmFrame;

            if (isNew) AssetDatabase.CreateAsset(asset, path);
            else EditorUtility.SetDirty(asset);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            int liveFrames = 0;
            foreach (bool flag in live) if (flag) liveFrames++;

            int turnFrames = 0;
            foreach (bool flag in canRotate) if (flag) turnFrames++;

            float playedSeconds = frameCount / (float)SimConfig.TicksPerSecond;
            string speedNote = Mathf.Approximately(playbackSpeed, 1f)
                ? $"({clip.length:F2}s)"
                : $"({playedSeconds:F2}s in game at {playbackSpeed:F2}x, clip is {clip.length:F2}s)";

            return $"Baked {path}\n" +
                   $"{frameCount} frames at {SimConfig.TicksPerSecond} Hz {speedNote}, " +
                   $"{sphereCount} spheres, {liveFrames} live sphere-frames, " +
                   $"turning allowed on {turnFrames}/{frameCount} frames.\n" +
                   (liveFrames == 0
                       ? "WARNING: nothing is ever live. Check that the clip's animation events call " +
                         $"'{enableEvent}' with collider names that match EnemyAttackEnableColliders."
                       : "");
        }

        private struct NamedCollider
        {
            public string Name;
            public Collider Collider;
        }

        private struct SphereDef
        {
            public string Name;
            public string ColliderName;
            public Collider Source;
            public Vector3 LocalOnCollider;
            public float Radius;
        }

        private struct Window
        {
            public int From;
            public int To;
        }

        private struct SpawnBake
        {
            public int Frame;
            public string Name;
            public ProjectileKind Kind;
            public Transform Origin;
        }
    }
}
