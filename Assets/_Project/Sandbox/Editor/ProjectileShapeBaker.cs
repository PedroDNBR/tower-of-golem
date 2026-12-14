using System.Text;
using TW.Sandbox.Net;
using TW.Sandbox.Sim;
using UnityEditor;
using UnityEngine;

namespace TW.Sandbox.EditorTools
{
    /// <summary>
    /// Measures a projectile prefab's actual model and reports the numbers the simulation needs, so the
    /// physical size stops being a guess typed into SimConfig by hand.
    ///
    /// The sim knows a projectile as a small sphere at its TIP, plus - for the sword - a blade length
    /// trailing behind that tip. Both of those are properties of the MODEL, and until now they were
    /// eyeballed: a mismatch is what made the sword collide where the picture did not show it. This reads
    /// the mesh bounds in the prefab's own local space and derives them:
    ///
    ///   tip offset / blade length = how far the model reaches along its local +Z (the way it flies)
    ///   radius                    = half its thickest cross-section
    ///
    /// It only REPORTS - nothing is written. Paste the lines it prints into SimConfig, so the values that
    /// decide collision stay in code where every peer is guaranteed to agree on them.
    ///
    /// Window: TW > Sandbox > Projectile Shape.
    /// </summary>
    public class ProjectileShapeBaker : EditorWindow
    {
        [SerializeField] private GameObject projectilePrefab;

        [Tooltip("Optional: the config to write the measurements into. Without one this only reports, and " +
                 "you copy the numbers across by hand.")]
        [SerializeField] private ProjectileConfigAsset writeInto;

        [Tooltip("Which projectile this prefab renders, so the report can compare against the values the " +
                 "simulation is using for it right now.")]
        [SerializeField] private ProjectileKind kind = ProjectileKind.Sword;

        [Tooltip("Include particle renderers. Off by default: a particle system's bounds are a runtime " +
                 "thing and would drown the real mesh (a fireball measures as its whole flame puff).")]
        [SerializeField] private bool includeParticles;

        [Tooltip("Fattens or thins the suggested radius. 1 = exactly half the model's thickest section. " +
                 "A blade is mostly air around the steel, so 0.5-0.8 usually feels better than 1.")]
        [Range(0.2f, 2f)]
        [SerializeField] private float radiusScale = 1f;

        private string report = "";

        [MenuItem("TW/Sandbox/Projectile Shape")]
        public static void Open() => GetWindow<ProjectileShapeBaker>("Projectile Shape");

        private void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "Measures a model so the sim's collision matches what you see.\n\n" +
                "The sim tracks a projectile as a sphere at its TIP; the blade length is how much model " +
                "trails behind it. Get these wrong and the sword catches on things the picture does not " +
                "show.\n\n" +
                "Pick the config first and the model fills itself in - the one it already ships. Measuring " +
                "a DIFFERENT model is how you try a replacement before committing it; Apply then writes " +
                "that model into the config too, so you can never measure one and ship another.",
                MessageType.Info);

            ProjectileConfigAsset previousTarget = writeInto;
            writeInto = (ProjectileConfigAsset)EditorGUILayout.ObjectField(
                "Config to Update", writeInto, typeof(ProjectileConfigAsset), false);

            // Follow the config: picking one brings in its model and its kind, so the common case needs no
            // second thought and the two prefab slots stop looking like rival settings.
            if (writeInto != null && writeInto != previousTarget)
            {
                if (writeInto.prefab != null) projectilePrefab = writeInto.prefab;
                kind = writeInto.kind;
            }

            projectilePrefab = (GameObject)EditorGUILayout.ObjectField(
                "Model to Measure", projectilePrefab, typeof(GameObject), false);

            if (writeInto != null && projectilePrefab != null && writeInto.prefab != projectilePrefab)
                EditorGUILayout.HelpBox(
                    $"This is NOT the model '{writeInto.name}' currently uses. Applying will switch it to " +
                    "this one.", MessageType.Warning);

            kind = (ProjectileKind)EditorGUILayout.EnumPopup("Kind", kind);
            includeParticles = EditorGUILayout.Toggle("Include Particles", includeParticles);
            radiusScale = EditorGUILayout.Slider("Radius Scale", radiusScale, 0.2f, 2f);

            EditorGUILayout.Space();

            using (new EditorGUI.DisabledScope(projectilePrefab == null))
                if (GUILayout.Button("Measure", GUILayout.Height(30)))
                    report = Measure(false);

            using (new EditorGUI.DisabledScope(projectilePrefab == null || writeInto == null))
                if (GUILayout.Button("Measure and Apply to Config", GUILayout.Height(24)))
                    report = Measure(true);

            if (!string.IsNullOrEmpty(report))
            {
                EditorGUILayout.Space();
                EditorGUILayout.SelectableLabel(report,
                    EditorStyles.textArea, GUILayout.ExpandHeight(true));
            }
        }

        private string Measure(bool apply)
        {
            GameObject instance = Instantiate(projectilePrefab);
            instance.hideFlags = HideFlags.HideAndDontSave;

            try
            {
                Transform root = instance.transform;
                root.position = Vector3.zero;
                root.rotation = Quaternion.identity;

                if (!TryMeasureLocalBounds(instance, root, out Bounds local, out int meshCount))
                {
                    return "No mesh found on this prefab.\n\n" +
                           (includeParticles
                               ? "It has no MeshRenderer or SkinnedMeshRenderer at all."
                               : "It may be particles only (a fireball usually is). Such a projectile has " +
                                 "no tip and no blade: leave its blade length at 0 and set the radius by " +
                                 "eye against the gizmo.");
                }

                float tip = local.max.z;
                float behind = local.min.z;

                // A blade is FLAT: its cross-section is thin one way and wide the other, so there is no one
                // right sphere for it. Half the thin side under-covers, half the wide side wraps it in air.
                // Suggest the middle and show both bounds, so the choice is made with eyes open.
                float thin = Mathf.Min(local.size.x, local.size.y);
                float wide = Mathf.Max(local.size.x, local.size.y);
                float radius = (thin + wide) * 0.25f * radiusScale;

                var text = new StringBuilder();
                text.AppendLine($"Measured {meshCount} mesh(es), in metres, prefab scale included:");
                text.AppendLine($"  size            {local.size.x:F2} x {local.size.y:F2} x {local.size.z:F2}");
                text.AppendLine($"  centre          {local.center.x:F2}, {local.center.y:F2}, {local.center.z:F2}");
                text.AppendLine($"  reaches to z =  {tip:F2}   <- the tip, ahead of the pivot");
                text.AppendLine($"  starts at  z =  {behind:F2}   <- behind the pivot");
                text.AppendLine();
                text.AppendLine("SUGGESTED");
                text.AppendLine($"  blade length / tip offset : {tip:F2}");
                text.AppendLine($"  radius                    : {radius:F2}   " +
                                $"(between {thin * 0.5f:F2} = half its thin side and " +
                                $"{wide * 0.5f:F2} = half its wide side, scaled {radiusScale:F2})");
                text.AppendLine();

                if (behind < -0.01f)
                {
                    text.AppendLine($"NOTE the model also extends {(-behind):F2} BEHIND its pivot. The sim " +
                                    "puts the tip on the contact point and draws the rest backwards, so " +
                                    "that part will hang past the hilt. Re-pivot the prefab at the hilt if " +
                                    "that looks wrong.");
                    text.AppendLine();
                }

                if (apply && writeInto != null)
                {
                    Undo.RecordObject(writeInto, "Apply measured projectile shape");
                    writeInto.radius = radius;
                    writeInto.bladeLength = tip;
                    writeInto.prefab = projectilePrefab;
                    EditorUtility.SetDirty(writeInto);
                    AssetDatabase.SaveAssets();

                    text.AppendLine($"APPLIED to {writeInto.name}: radius {radius:F2}, blade length " +
                                    $"{tip:F2}, prefab {projectilePrefab.name}.");
                    text.AppendLine("Because the config holds both, the model is now drawn pulled back by " +
                                    "exactly the length gameplay collides along - they cannot drift apart.");
                    return text.ToString();
                }

                text.AppendLine(CompareWithSim(kind, tip, radius));
                return text.ToString();
            }
            finally
            {
                DestroyImmediate(instance);
            }
        }

        /// <summary>
        /// Combined mesh bounds in METRES, as the sim and the view use them. The root is parked at the
        /// origin unrotated but keeps its prefab SCALE, so world space here is exactly "the model as it
        /// will be spawned" - measuring in the root's unscaled local space instead would divide out that
        /// scale and report a sword several times its real length. Each mesh's own bounds corners are
        /// transformed, rather than reading Renderer.bounds, which is a runtime world-space value.
        /// </summary>
        private bool TryMeasureLocalBounds(GameObject instance, Transform root, out Bounds local, out int meshCount)
        {
            local = default;
            meshCount = 0;

            foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>(true))
            {
                if (!includeParticles && renderer is ParticleSystemRenderer) continue;

                Mesh mesh = null;
                if (renderer is SkinnedMeshRenderer skinned) mesh = skinned.sharedMesh;
                else if (renderer.TryGetComponent(out MeshFilter filter)) mesh = filter.sharedMesh;
                if (mesh == null) continue;

                Bounds meshBounds = mesh.bounds;
                for (int corner = 0; corner < 8; corner++)
                {
                    var offset = new Vector3(
                        (corner & 1) == 0 ? meshBounds.min.x : meshBounds.max.x,
                        (corner & 2) == 0 ? meshBounds.min.y : meshBounds.max.y,
                        (corner & 4) == 0 ? meshBounds.min.z : meshBounds.max.z);

                    // World space, with the root at the origin: metres, prefab scale included.
                    Vector3 point = renderer.transform.TransformPoint(offset);
                    if (meshCount == 0 && corner == 0) local = new Bounds(point, Vector3.zero);
                    else local.Encapsulate(point);
                }

                meshCount++;
            }

            return meshCount > 0;
        }

        /// <summary>What the simulation is using today, and the lines to change if it disagrees.</summary>
        private static string CompareWithSim(ProjectileKind kind, float tip, float radius)
        {
            float currentRadius = kind switch
            {
                ProjectileKind.Rock => SimConfig.RockRadius.ToFloat(),
                ProjectileKind.Sword => SimConfig.SwordRadius.ToFloat(),
                _ => SimConfig.FireRadius.ToFloat(),
            };

            string radiusField = kind switch
            {
                ProjectileKind.Rock => "RockRadius",
                ProjectileKind.Sword => "SwordRadius",
                _ => "FireRadius",
            };

            var text = new StringBuilder();
            text.AppendLine("THE SIM IS CURRENTLY USING");
            text.AppendLine($"  {radiusField} = {currentRadius:F2}   (measured suggests {radius:F2})");

            if (kind == ProjectileKind.Sword)
            {
                float currentLength = SimConfig.SwordBladeLength.ToFloat();
                text.AppendLine($"  SwordBladeLength = {currentLength:F2}   (measured suggests {tip:F2})");
                text.AppendLine();
                text.AppendLine("PASTE INTO SimConfig");
                text.AppendLine($"  public static readonly Fix64 {radiusField} = Fix64.FromFloat({radius:F2}f);");
                text.AppendLine($"  public static readonly Fix64 SwordBladeLength = Fix64.FromFloat({tip:F2}f);");
                text.AppendLine();
                text.AppendLine($"AND set the Sword row's tipOffset on SandboxSimView to {tip:F2} " +
                                "- it must equal SwordBladeLength, or gameplay and the picture disagree.");
            }
            else
            {
                text.AppendLine();
                text.AppendLine("PASTE INTO SimConfig");
                text.AppendLine($"  public static readonly Fix64 {radiusField} = Fix64.FromFloat({radius:F2}f);");
            }

            return text.ToString();
        }
    }
}
