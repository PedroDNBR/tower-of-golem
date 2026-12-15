using System.Collections.Generic;
using System.Linq;
using System.Text;
using TW.Sandbox.Net;
using TW.Sandbox.Sim;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace TW.Sandbox.EditorTools
{
    /// <summary>
    /// One click from the live FireGuardian to its sim moveset: bakes every clip its ActionSnapshots play
    /// (plus RecoverWeapon) at the speed and direction its Animator state plays them, then writes an
    /// EnemyMovesetAsset carrying the snapshots' scores, recoveries and windows, and the projectile configs
    /// of its two spells. Re-run it whenever the live boss changes; it overwrites in place, so references
    /// to the assets survive.
    /// </summary>
    public static class FireGuardianMovesetBaker
    {
        private const string BossPrefab = "Assets/_Project/Prefabs/AI/Bosses/FireGuardian.prefab";
        private const string OutputFolder = "Assets/_Project/Sandbox/Baked";
        private const string MovesetPath = "Assets/_Project/Sandbox/FireGuardianMoveset.asset";
        private const string RecoverWeaponState = "RecoverWeapon";

        // The live spawner's pool ids -> the sim's projectile kinds.
        private static readonly Dictionary<string, ProjectileKind> KindByPoolId = new()
        {
            { "FireSwordProjectile", ProjectileKind.Sword },
            { "FireBallProjectile", ProjectileKind.EnemyFireball },
            { "FireWaveProjectile", ProjectileKind.FireWave },
        };

        [MenuItem("TW/Sandbox/Bake FireGuardian Moveset")]
        public static void BakeFromMenu()
        {
            string report = Bake();
            Debug.Log(report);
            EditorUtility.DisplayDialog("FireGuardian moveset", report.Length > 1500 ? report.Substring(0, 1500) + "..." : report, "OK");
        }

        public static string Bake()
        {
            var report = new StringBuilder();
            var rig = AssetDatabase.LoadAssetAtPath<GameObject>(BossPrefab);
            if (rig == null) return $"No boss prefab at {BossPrefab}.";

            var boss = rig.GetComponent<TW.Boss>();
            var animator = rig.GetComponentInChildren<Animator>(true);
            var controller = animator != null ? animator.runtimeAnimatorController as UnityEditor.Animations.AnimatorController : null;
            if (boss == null || controller == null) return "The boss prefab needs a Boss and an Animator with a controller.";

            Dictionary<string, AnimatorState> states = CollectStates(controller);
            Dictionary<string, ProjectileKind> kindBySpawnName = SpawnKinds(rig);

            // Clips used by more than one state (the two sideway dodges share one) need per-state assets.
            var clipUse = new Dictionary<Motion, int>();
            foreach (AnimatorState state in states.Values)
                if (state.motion != null) clipUse[state.motion] = clipUse.TryGetValue(state.motion, out int n) ? n + 1 : 1;

            AttackTableAsset BakeState(string stateName)
            {
                if (!states.TryGetValue(stateName, out AnimatorState state) || !(state.motion is AnimationClip clip))
                {
                    report.AppendLine($"!! {stateName}: no Animator state with a clip; skipped.");
                    return null;
                }

                bool reversed = state.speed < 0f;
                float speed = Mathf.Max(0.05f, Mathf.Abs(state.speed));
                bool shared = clipUse.TryGetValue(clip, out int uses) && uses > 1;
                string assetName = shared ? "Guardian" + stateName : clip.name;
                ProjectileKind kind = KindFor(clip, kindBySpawnName);

                string result = AttackBaker.BakeClip(rig, clip, kind, speed, OutputFolder, reversed, assetName, stateName);
                var asset = AssetDatabase.LoadAssetAtPath<AttackTableAsset>($"{OutputFolder}/Attack_{assetName}.asset");
                report.AppendLine($"== {stateName} <- {clip.name}{(reversed ? " (reversed)" : "")} x{speed}: " +
                                  result.Replace("\n", " | "));
                if (asset != null) report.Append(SetEndFrame(asset, state));
                if (asset != null) report.AppendLine("   " + Describe(asset));
                return asset;
            }

            var moves = new List<EnemyMovesetAsset.Move>();
            foreach (TW.ActionSnapshot snapshot in boss.actionSnapshots)
            {
                if (snapshot == null) continue;
                AttackTableAsset table = BakeState(snapshot.anim);
                moves.Add(new EnemyMovesetAsset.Move
                {
                    name = snapshot.anim,
                    attack = table,
                    score = snapshot.score,
                    recoverySeconds = snapshot.recoveryTime,
                    minDistance = snapshot.minDist,
                    maxDistance = snapshot.maxDist,
                    minAngle = snapshot.minAngle,
                    maxAngle = snapshot.maxAngle,
                });
            }

            AttackTableAsset recover = BakeState(RecoverWeaponState);

            var moveset = AssetDatabase.LoadAssetAtPath<EnemyMovesetAsset>(MovesetPath);
            bool isNew = moveset == null;
            if (isNew) moveset = ScriptableObject.CreateInstance<EnemyMovesetAsset>();

            moveset.moves = moves.ToArray();
            moveset.recoverWeapon = recover;
            moveset.walkSpeed = boss.walkSpeed;
            moveset.sightRange = boss.maxSightRangeRadius;
            moveset.stoppingDistance = boss.stoppingDistance;
            moveset.threatRetarget = true;

            if (isNew) AssetDatabase.CreateAsset(moveset, MovesetPath);
            else EditorUtility.SetDirty(moveset);

            report.AppendLine($"Moveset: {MovesetPath} ({moves.Count} moves, walk {boss.walkSpeed} m/s, sight {boss.maxSightRangeRadius} m, " +
                              $"stop {boss.stoppingDistance} m, recover-weapon {(recover != null ? recover.name : "none")}).");

            report.AppendLine(EnsureSpellConfig("Assets/_Project/Sandbox/EnemyFireball.asset", ProjectileKind.EnemyFireball,
                "Assets/_Project/Prefabs/Spell/FireBallSpell.prefab"));
            report.AppendLine(EnsureSpellConfig("Assets/_Project/Sandbox/FireWave.asset", ProjectileKind.FireWave,
                "Assets/_Project/Prefabs/Spell/FireWaveProjectile.prefab"));

            AssetDatabase.SaveAssets();
            return report.ToString();
        }

        private static Dictionary<string, AnimatorState> CollectStates(UnityEditor.Animations.AnimatorController controller)
        {
            var result = new Dictionary<string, AnimatorState>();
            void Walk(AnimatorStateMachine machine)
            {
                foreach (ChildAnimatorState child in machine.states)
                    if (!result.ContainsKey(child.state.name)) result[child.state.name] = child.state;
                foreach (ChildAnimatorStateMachine sub in machine.stateMachines) Walk(sub.stateMachine);
            }
            foreach (AnimatorControllerLayer layer in controller.layers) Walk(layer.stateMachine);
            return result;
        }

        /// <summary>SpawnAttack names (EnemyAttackSpawner.attackName) -> projectile kind, through the pool id.</summary>
        private static Dictionary<string, ProjectileKind> SpawnKinds(GameObject rig)
        {
            var result = new Dictionary<string, ProjectileKind>();
            var spawner = rig.GetComponentInChildren<TW.EnemyAttackSpawner>(true);
            if (spawner == null) return result;

            SerializedProperty list = new SerializedObject(spawner).FindProperty("attackAttackDataList");
            for (int i = 0; list != null && i < list.arraySize; i++)
            {
                SerializedProperty element = list.GetArrayElementAtIndex(i);
                string attackName = element.FindPropertyRelative("attackName").stringValue;
                string poolId = element.FindPropertyRelative("attackId").stringValue;
                if (KindByPoolId.TryGetValue(poolId ?? "", out ProjectileKind kind)) result[attackName] = kind;
            }
            return result;
        }

        private static ProjectileKind KindFor(AnimationClip clip, Dictionary<string, ProjectileKind> kindBySpawnName)
        {
            foreach (AnimationEvent evt in clip.events)
                if (evt.functionName == "SpawnAttack" && kindBySpawnName.TryGetValue(evt.stringParameter?.Trim() ?? "", out ProjectileKind kind))
                    return kind;
            return ProjectileKind.Sword; // no spawns: the kind is never read
        }

        /// <summary>
        /// The live attack state's exit-time transition into locomotion is where its isBusy drops (the
        /// Blend Tree's OnStateEnterBool fires as the transition starts), so that is where the sim's attack
        /// ends. Anything baked after it would never run: reported loudly.
        /// </summary>
        private static string SetEndFrame(AttackTableAsset asset, AnimatorState state)
        {
            AnimatorStateTransition exit = null;
            foreach (AnimatorStateTransition t in state.transitions)
                if (t.hasExitTime && t.conditions.Length == 0) { exit = t; break; }

            asset.endFrame = exit == null ? -1 : Mathf.Clamp(Mathf.RoundToInt(exit.exitTime * asset.frameCount), 1, asset.frameCount);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            if (exit == null) return "   no exit-time transition: the attack runs the whole clip\n";

            int end = asset.endFrame;
            var late = new StringBuilder();
            for (int f = end; f < asset.frameCount; f++)
                for (int sphere = 0; sphere < asset.sphereCount; sphere++)
                    if (asset.live[f * asset.sphereCount + sphere]) { late.Append($" hitbox@{f}"); f = asset.frameCount; break; }
            foreach (int f in asset.spawnFrames) if (f >= end) late.Append($" spawn@{f}");
            foreach (int f in new[] { asset.disarmFrame, asset.recallFrame, asset.rearmFrame }) if (f >= end) late.Append($" weapon@{f}");

            return $"   busy until frame {end}/{asset.frameCount} (exit time {exit.exitTime:F4}, blend {exit.duration} s)" +
                   (late.Length > 0 ? $"  !! LOST AFTER EXIT:{late}" : "") + "\n";
        }

        private static string Describe(AttackTableAsset asset)
        {
            var windows = new List<string>();
            int sphereCount = asset.sphereCount;
            bool wasLive = false;
            int from = 0;
            for (int f = 0; f <= asset.frameCount; f++)
            {
                bool any = false;
                for (int s = 0; f < asset.frameCount && s < sphereCount && !any; s++) any = asset.live[f * sphereCount + s];
                if (any && !wasLive) from = f;
                if (!any && wasLive) windows.Add($"{from}-{f - 1}");
                wasLive = any;
            }

            var damages = new SortedSet<float>();
            for (int s = 0; s < sphereCount; s++)
                for (int f = 0; f < asset.frameCount; f++)
                    if (asset.live[f * sphereCount + s])
                    {
                        damages.Add(Fix64.FromRaw(asset.damages[s]).ToFloat());
                        break;
                    }

            Vector3 root = Vector3.zero;
            for (int f = 0; f < asset.frameCount; f++)
                root += new Vector3(Fix64.FromRaw(asset.rootDelta[f * 3]).ToFloat(), 0f, Fix64.FromRaw(asset.rootDelta[f * 3 + 2]).ToFloat());

            string spawns = asset.spawnFrames.Length == 0 ? "none"
                : $"{asset.spawnFrames.Length}x {(ProjectileKind)asset.spawnKinds[0]} at {string.Join(",", asset.spawnFrames)}";
            return $"frames {asset.frameCount}, hit windows [{string.Join(" ", windows)}], damage {{{string.Join(",", damages)}}}, " +
                   $"root motion ({root.x:F2}, {root.z:F2}) m, spawns {spawns}, weapon disarm/recall/rearm " +
                   $"{asset.disarmFrame}/{asset.recallFrame}/{asset.rearmFrame}";
        }

        private static string EnsureSpellConfig(string path, ProjectileKind kind, string prefabPath)
        {
            var config = AssetDatabase.LoadAssetAtPath<ProjectileConfigAsset>(path);
            bool isNew = config == null;
            if (!isNew) return $"Projectile config kept as authored: {path}";

            config = ScriptableObject.CreateInstance<ProjectileConfigAsset>();
            config.kind = kind;
            config.ResetToSimDefaults();
            config.prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            AssetDatabase.CreateAsset(config, path);
            return $"Projectile config created: {path} ({kind}, prefab {(config.prefab != null ? config.prefab.name : "missing")})";
        }
    }
}
