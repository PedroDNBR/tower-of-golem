using System;
using System.Collections.Generic;
using System.IO;
using TW.Sandbox.Net;
using TW.Sandbox.Sim;
using UnityEditor;
using UnityEngine;

namespace TW.Sandbox.EditorTools
{
    /// <summary>
    /// Bakes an enemy's body from the primitive colliders already authored on its prefab: everything on
    /// the Hitbox layer (the ones carrying ShouldReceiveDamage).
    ///
    /// One click, no animation involved. Unlike an attack - whose hitbox sweeps metres across the arena
    /// and genuinely needs a position per tick - a body stays put, so the bind pose is close enough for a
    /// game about rolling into things. The per-frame machinery is there to upgrade a specific boss later
    /// if it ever matters.
    ///
    /// Window: TW > Sandbox > Hurtbox Baker.
    /// </summary>
    public class HurtboxBaker : EditorWindow
    {
        [SerializeField] private GameObject rigPrefab;
        [SerializeField] private string outputFolder = "Assets/_Project/Sandbox/Baked";

        [Tooltip("Pose to bake the STILL body in. Leave empty for the bind pose - a humanoid T-pose. " +
                 "Assign the idle clip to get a natural stance instead.")]
        [SerializeField] private AnimationClip poseClip;

        [Tooltip("Time in the pose clip to sample, in seconds.")]
        [Min(0f)]
        [SerializeField] private float poseTime;

        [Header("Walk cycle (optional)")]
        [Tooltip("Walk clip to bake a gait cycle from. The body's hurtbox will follow the stride while " +
                 "the enemy walks. Leave empty to bake only the still body.")]
        [SerializeField] private AnimationClip walkClip;

        [Tooltip("How many poses to sample across one walk cycle. 4-8 is plenty - the sim blends between " +
                 "them. Your '3 points' would be 4 here (the loop closes back to the first).")]
        [Range(2, 16)]
        [SerializeField] private int gaitFrames = 6;

        [Tooltip("Layer holding the body colliders. In this project: Hitbox.")]
        [SerializeField] private string hurtboxLayer = "Hitbox";

        [Tooltip("Also accept anything with a ShouldReceiveDamage component, whatever its layer.")]
        [SerializeField] private bool alsoUseShouldReceiveDamage = true;

        [Tooltip("0 = derive the count from the shape, so a long arm gets enough spheres to be covered " +
                 "without gaps. Set a number only to force it.")]
        [SerializeField] private int spheresPerCollider;

        [Tooltip("Fattens every body sphere. 1 = exactly the collider.")]
        [Range(0.5f, 2f)]
        [SerializeField] private float radiusScale = 1f;

        private string status = "";

        [MenuItem("TW/Sandbox/Hurtbox Baker")]
        public static void Open() => GetWindow<HurtboxBaker>("Hurtbox Baker");

        private void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "Bakes the enemy's body to spheres from the primitive colliders already on the prefab. " +
                "Used for ram damage and for stopping the player rolling through the enemy.",
                MessageType.Info);

            rigPrefab = (GameObject)EditorGUILayout.ObjectField("Enemy prefab", rigPrefab, typeof(GameObject), false);
            poseClip = (AnimationClip)EditorGUILayout.ObjectField("Idle/pose clip (optional)", poseClip, typeof(AnimationClip), false);
            if (poseClip != null) poseTime = Mathf.Max(0f, EditorGUILayout.FloatField("Pose time (s)", poseTime));
            walkClip = (AnimationClip)EditorGUILayout.ObjectField("Walk clip (optional)", walkClip, typeof(AnimationClip), false);
            if (walkClip != null) gaitFrames = EditorGUILayout.IntSlider("Gait poses", gaitFrames, 2, 16);
            hurtboxLayer = EditorGUILayout.TextField("Hurtbox layer", hurtboxLayer);
            alsoUseShouldReceiveDamage = EditorGUILayout.Toggle("Also use ShouldReceiveDamage", alsoUseShouldReceiveDamage);
            spheresPerCollider = Mathf.Max(0, EditorGUILayout.IntField("Spheres per collider (0 = auto)", spheresPerCollider));
            radiusScale = EditorGUILayout.Slider("Radius scale", radiusScale, 0.5f, 2f);
            outputFolder = EditorGUILayout.TextField("Output folder", outputFolder);

            EditorGUILayout.Space();

            using (new EditorGUI.DisabledScope(rigPrefab == null))
            {
                if (GUILayout.Button("Bake body", GUILayout.Height(30))) status = Bake();
            }

            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.None);
        }

        private string Bake()
        {
            GameObject instance = Instantiate(rigPrefab);
            instance.hideFlags = HideFlags.HideAndDontSave;

            try
            {
                // Same frame as the attack baker: stood at the origin, upright, feet on the ground.
                instance.transform.position = Vector3.zero;
                instance.transform.rotation = Quaternion.identity;

                return BakeInstance(instance);
            }
            finally
            {
                if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
                DestroyImmediate(instance);
            }
        }

        /// <summary>One body sphere: fixed local point on its collider, evaluated at each pose.</summary>
        private struct BodySphere
        {
            public Collider Source;
            public Vector3 LocalOnCollider;
            public float Radius;
            public string Name;
        }

        private string BakeInstance(GameObject instance)
        {
            List<Collider> colliders = CollectHurtboxColliders(instance);
            if (colliders.Count == 0)
                return $"No body colliders found. Expected primitives on layer '{hurtboxLayer}'" +
                       (alsoUseShouldReceiveDamage ? " or carrying ShouldReceiveDamage." : ".");

            Animator animator = instance.GetComponentInChildren<Animator>();
            Transform root = animator != null ? animator.transform : instance.transform;

            // Capture the sphere sample points once, in each collider's local space, so the SAME spheres
            // can be re-evaluated at any animation pose.
            var spheres = new List<BodySphere>();
            foreach (Collider collider in colliders)
            {
                int index = 0;
                foreach ((Vector3 world, float radius) in
                         ColliderSpheres.Approximate(collider, radiusScale, 1, spheresPerCollider))
                {
                    spheres.Add(new BodySphere
                    {
                        Source = collider,
                        LocalOnCollider = collider.transform.InverseTransformPoint(world),
                        Radius = radius,
                        Name = $"{collider.name}#{index++}",
                    });
                }
            }

            AnimationMode.StartAnimationMode();

            // Still body: sampled at the idle pose (or bind pose if no clip).
            SampleClip(animator, poseClip, poseTime);
            var staticOffsets = SampleSpheres(spheres, root);

            // Gait cycle: N poses evenly across the walk clip.
            var gaitOffsets = new long[0];
            if (walkClip != null && gaitFrames >= 2)
            {
                gaitOffsets = new long[gaitFrames * spheres.Count * 3];
                for (int frame = 0; frame < gaitFrames; frame++)
                {
                    float time = walkClip.length * frame / gaitFrames; // [0, length), loops back to 0
                    SampleClip(animator, walkClip, time);

                    long[] frameOffsets = SampleSpheres(spheres, root);
                    Array.Copy(frameOffsets, 0, gaitOffsets, frame * spheres.Count * 3, frameOffsets.Length);
                }
            }

            AnimationMode.StopAnimationMode();

            var radii = new long[spheres.Count];
            var names = new string[spheres.Count];
            for (int i = 0; i < spheres.Count; i++)
            {
                radii[i] = Fix64.FromFloat(spheres[i].Radius).Raw;
                names[i] = spheres[i].Name;
            }

            return WriteAsset(staticOffsets, radii, names, walkClip != null ? gaitFrames : 0, gaitOffsets);
        }

        private static void SampleClip(Animator animator, AnimationClip clip, float time)
        {
            if (clip == null || animator == null) return;

            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(animator.gameObject, clip, Mathf.Min(time, clip.length));
            AnimationMode.EndSampling();
        }

        /// <summary>World positions of the captured spheres at the current pose, foot-referenced, yaw-aligned.</summary>
        private static long[] SampleSpheres(List<BodySphere> spheres, Transform root)
        {
            float groundY = SimConfig.GroundY.ToFloat();
            Vector3 rootPos = root.position;
            Quaternion inverseYaw = Quaternion.Inverse(Quaternion.Euler(0f, root.eulerAngles.y, 0f));

            var offsets = new long[spheres.Count * 3];
            for (int i = 0; i < spheres.Count; i++)
            {
                Vector3 world = spheres[i].Source.transform.TransformPoint(spheres[i].LocalOnCollider);

                Vector3 flat = world - rootPos;
                flat.y = 0f;
                Vector3 local = inverseYaw * flat;

                offsets[i * 3 + 0] = Fix64.FromFloat(local.x).Raw;
                offsets[i * 3 + 1] = Fix64.FromFloat(world.y - groundY).Raw;
                offsets[i * 3 + 2] = Fix64.FromFloat(local.z).Raw;
            }

            return offsets;
        }

        private List<Collider> CollectHurtboxColliders(GameObject instance)
        {
            int layer = LayerMask.NameToLayer(hurtboxLayer);
            var found = new List<Collider>();

            foreach (Collider collider in instance.GetComponentsInChildren<Collider>(true))
            {
                bool onLayer = layer >= 0 && collider.gameObject.layer == layer;
                bool marked = alsoUseShouldReceiveDamage &&
                              collider.GetComponent<ShouldReceiveDamage>() != null;

                // Primitives only: a mesh collider has no sensible sphere approximation here.
                bool primitive = ColliderSpheres.IsPrimitive(collider);

                if ((onLayer || marked) && primitive) found.Add(collider);
            }

            return found;
        }

        private string WriteAsset(long[] offsets, long[] radii, string[] names, int gaitFrameCount, long[] gaitOffsets)
        {
            if (!Directory.Exists(outputFolder)) Directory.CreateDirectory(outputFolder);

            string path = Path.Combine(outputFolder, $"Hurtbox_{rigPrefab.name}.asset").Replace('\\', '/');

            HurtboxSetAsset asset = AssetDatabase.LoadAssetAtPath<HurtboxSetAsset>(path);
            bool isNew = asset == null;
            if (isNew) asset = CreateInstance<HurtboxSetAsset>();

            asset.sourcePrefab = rigPrefab;
            asset.offsets = offsets;
            asset.radii = radii;
            asset.sphereNames = names;
            asset.gaitFrameCount = gaitFrameCount;
            asset.gaitOffsets = gaitOffsets;

            if (isNew) AssetDatabase.CreateAsset(asset, path);
            else EditorUtility.SetDirty(asset);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            float tallest = float.MinValue;
            float lowest = float.MaxValue;

            for (int i = 0; i < radii.Length; i++)
            {
                tallest = Mathf.Max(tallest, asset.OffsetFloat(i).y + asset.RadiusFloat(i));
                lowest = Mathf.Min(lowest, asset.OffsetFloat(i).y - asset.RadiusFloat(i));
            }

            // Height is measured from the ground, so a body reaching well below 0 means the rig was not
            // standing on the ground when it was measured - the fastest way to spot a bad pivot.
            string warning = lowest < -0.2f
                ? $"\nWARNING: the body reaches {lowest:F2} m, i.e. below the floor. The rig's pivot is " +
                  "probably not at its feet, so everything will sit low in game."
                : "";

            string gaitNote = gaitFrameCount > 0
                ? $"\nGait cycle: {gaitFrameCount} poses across the walk clip."
                : "\nNo walk clip: still body only.";

            return $"Baked {path}\n{radii.Length} spheres from {names.Length} samples, " +
                   $"spanning {lowest:F2} m to {tallest:F2} m above the ground.{gaitNote}" + warning;
        }
    }
}
