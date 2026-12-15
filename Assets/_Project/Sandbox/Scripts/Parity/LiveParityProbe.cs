using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace TW.Sandbox.Parity
{
    /// <summary>
    /// Records how the ORIGINAL game (PhysX ball + NavMesh/Animator boss) behaves, so the deterministic sim
    /// can be tuned against numbers instead of memory. Add it at runtime in Play mode of an original boss
    /// scene (TestBossArena). It drives the local player with scripted input, records every physics step,
    /// writes CSVs + a summary to Logs/Parity/, and leaves the summary in <see cref="LastReport"/>.
    /// Nothing in the game references it; it is a measuring tool only.
    /// </summary>
    public class LiveParityProbe : MonoBehaviour
    {
        public static string LastReport;
        public static bool Running;

        [Tooltip("Seconds each boss-distance trial lasts.")]
        public float bossTrialSeconds = 20f;
        public float[] bossTrialDistances = { 8f, 3f };

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private readonly StringBuilder summary = new StringBuilder();
        private string outDir;

        private PlayerController player;
        private Rigidbody rigid;
        private FieldInfo movementField;
        private float arenaY;

        private void Start()
        {
            Running = true;
            LastReport = null;
            outDir = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Logs", "Parity");
            Directory.CreateDirectory(outDir);
            StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            player = FindLocalPlayer();
            Boss boss = FindFirstObjectByType<Boss>();
            if (player == null) { Finish("no local PlayerController"); yield break; }

            rigid = player.PlayerMovement.GetRigidbody();
            movementField = typeof(PlayerController).GetField("movement", BindingFlags.NonPublic | BindingFlags.Instance);

            // The scene opens on an intro dialogue that holds both the player's input and the boss AI
            // (EnemyController / PlayerController wait for OnDialogEnded). Close it the way the game does.
            yield return CloseIntroDialogue();

            summary.AppendLine($"fixedDeltaTime={Time.fixedDeltaTime.ToString(Inv)} gravity={Physics.gravity.y.ToString(Inv)} " +
                               $"defaultMaxAngularSpeed={Physics.defaultMaxAngularSpeed.ToString(Inv)}");
            DescribePlayer();
            if (boss != null) DescribeBoss(boss);

            // Keep the boss out of the player-only trials.
            if (boss != null) PauseBoss(boss, true);

            arenaY = rigid.position.y;
            summary.AppendLine("--- arena (TestBossArena ground at -6,-12)");
            yield return PlayerTrials(new Vector3(-6f, arenaY, -12f), "arena");

            // The arena floor is bumpy: the ball hops over triangle edges and loses speed there. A flat lab
            // far below the level isolates the ball physics itself, for a like-for-like sim comparison.
            GameObject lab = BuildFlatLab();
            summary.AppendLine("--- flat lab (temporary box floor, default material)");
            yield return PlayerTrials(new Vector3(0f, FlatLabTop + rigid.GetComponent<SphereCollider>().radius * rigid.transform.lossyScale.x + 0.02f, 0f), "flat");
            Destroy(lab);

            if (boss != null)
            {
                PauseBoss(boss, false);
                foreach (float d in bossTrialDistances) yield return BossTrial(boss, d);
            }

            SetMove(Vector2.zero);
            Finish(null);
        }

        private IEnumerator CloseIntroDialogue()
        {
            var menu = DialogueMenu.instance;
            for (int i = 0; i < 60 && menu != null && menu.gameObject.activeInHierarchy; i++)
            {
                if (menu.NextButton != null) menu.NextButton.onClick.Invoke();
                yield return new WaitForSecondsRealtime(0.1f);
            }
            if (menu != null && menu.gameObject.activeInHierarchy) menu.gameObject.SetActive(false);
            yield return new WaitForSecondsRealtime(0.2f);
            summary.AppendLine($"intro dialogue closed: {(menu == null ? "none in scene" : (!menu.gameObject.activeInHierarchy).ToString())}");
        }

        // ---------------------------------------------------------------- player

        private const float FlatLabTop = -200f;

        private GameObject BuildFlatLab()
        {
            var lab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            lab.name = "ParityFlatLab";
            lab.transform.position = new Vector3(0f, FlatLabTop - 0.5f, 0f);
            lab.transform.localScale = new Vector3(400f, 1f, 400f);
            // The ball only counts as grounded over its groundLayer, so the lab joins the first one of them.
            var maskField = typeof(PlayerMovement).GetField("groundLayer", BindingFlags.NonPublic | BindingFlags.Instance);
            int mask = maskField != null ? ((LayerMask)maskField.GetValue(player.PlayerMovement)).value : 1;
            for (int layer = 0; layer < 32; layer++) if ((mask & (1 << layer)) != 0) { lab.layer = layer; break; }
            return lab;
        }

        private IEnumerator PlayerTrials(Vector3 start, string tag)
        {
            PlaceStill(start);
            yield return Wait(1.5f);

            var samples = new List<Sample>();
            float t0 = Time.fixedTime;

            // 1. Full input along +X for 4 s from rest, 2. release for 4 s.
            SetMove(new Vector2(1f, 0f));
            yield return Record(samples, t0, 4f, "drive");
            SetMove(Vector2.zero);
            yield return Record(samples, t0, 4f, "coast");

            Summarize("drive", samples, t0);
            WriteCsv($"live_player_drive_{tag}.csv", samples);

            // 3. Jump from rest.
            var jump = new List<Sample>();
            PlaceStill(start);
            yield return Wait(3f); // stamina regen: jump/dash both spend it
            float jumpY0 = rigid.position.y;
            float tj = Time.fixedTime;
            player.PlayerMovement.Jump();
            yield return Record(jump, tj, 2f, "jump");
            float peak = float.MinValue, peakT = 0;
            foreach (var s in jump) if (s.pos.y > peak) { peak = s.pos.y; peakT = s.t; }
            summary.AppendLine($"jump: rise={(peak - jumpY0).ToString("F3", Inv)} m at t={peakT.ToString("F3", Inv)} s");
            WriteCsv($"live_player_jump_{tag}.csv", jump);

            // 4. Dash from rest along +X.
            var dash = new List<Sample>();
            PlaceStill(start);
            yield return Wait(3f);
            Vector3 dashStart = rigid.position;
            float td = Time.fixedTime;
            player.PlayerMovement.Dash(1f, 0f);
            yield return Record(dash, td, 2f, "dash");
            float dashPeak = 0;
            foreach (var s in dash) dashPeak = Mathf.Max(dashPeak, Horizontal(s.vel));
            Vector3 after1s = dash.Find(s => s.t >= 1f).pos;
            summary.AppendLine($"dash: peakSpeed={dashPeak.ToString("F3", Inv)} m/s, travel1s={Flat(after1s - dashStart).ToString("F3", Inv)} m, " +
                               $"travel2s={Flat(dash[dash.Count - 1].pos - dashStart).ToString("F3", Inv)} m");
            WriteCsv($"live_player_dash_{tag}.csv", dash);
        }

        private void Summarize(string label, List<Sample> samples, float t0)
        {
            float top = 0;
            foreach (var s in samples) if (s.phase == "drive") top = Mathf.Max(top, Horizontal(s.vel));
            float t50 = -1, t90 = -1, v1 = 0, v2 = 0, v4 = 0;
            foreach (var s in samples)
            {
                if (s.phase != "drive") continue;
                float v = Horizontal(s.vel);
                if (t50 < 0 && v >= 0.5f * top) t50 = s.t;
                if (t90 < 0 && v >= 0.9f * top) t90 = s.t;
                if (s.t <= 1f) v1 = v;
                if (s.t <= 2f) v2 = v;
                if (s.t <= 4f) v4 = v;
            }

            Sample coastStart = samples.Find(s => s.phase == "coast");
            float vStart = Horizontal(coastStart.vel);
            float tHalf = -1, tStop = -1;
            foreach (var s in samples)
            {
                if (s.phase != "coast") continue;
                float v = Horizontal(s.vel);
                if (tHalf < 0 && v <= 0.5f * vStart) tHalf = s.t - coastStart.t;
                if (tStop < 0 && v <= 0.1f * vStart) tStop = s.t - coastStart.t;
            }
            float coastDist = Flat(samples[samples.Count - 1].pos - coastStart.pos);

            summary.AppendLine($"{label}: top={top.ToString("F3", Inv)} m/s v@1s={v1.ToString("F3", Inv)} v@2s={v2.ToString("F3", Inv)} " +
                               $"v@4s={v4.ToString("F3", Inv)} t50={t50.ToString("F3", Inv)} t90={t90.ToString("F3", Inv)}");
            summary.AppendLine($"coast: from={vStart.ToString("F3", Inv)} m/s halfAfter={tHalf.ToString("F3", Inv)} s " +
                               $"10%After={tStop.ToString("F3", Inv)} s distance4s={coastDist.ToString("F3", Inv)} m");
        }

        private void DescribePlayer()
        {
            var col = rigid.GetComponent<SphereCollider>();
            var mat = col != null ? col.sharedMaterial : null;
            float speedVar = ReadNetworkFloat(player.PlayerMovement, "speed");
            summary.AppendLine($"player rb: mass={rigid.mass.ToString(Inv)} linDamp={rigid.linearDamping.ToString(Inv)} angDamp={rigid.angularDamping.ToString(Inv)} " +
                               $"maxAngVel={rigid.maxAngularVelocity.ToString(Inv)} inertia={rigid.inertiaTensor} radius={(col ? col.radius * rigid.transform.lossyScale.x : -1).ToString(Inv)} " +
                               $"interp={rigid.interpolation} collision={rigid.collisionDetectionMode}");
            summary.AppendLine($"player material: {(mat ? $"{mat.name} dynFric={mat.dynamicFriction.ToString(Inv)} statFric={mat.staticFriction.ToString(Inv)} bounce={mat.bounciness.ToString(Inv)} fricCombine={mat.frictionCombine} bounceCombine={mat.bounceCombine}" : "none (default)")}");
            summary.AppendLine($"player tuning: speed={speedVar.ToString(Inv)} jump={ReadNetworkFloat(player.PlayerMovement, "jump").ToString(Inv)} " +
                               $"dash={ReadNetworkFloat(player.PlayerMovement, "dash").ToString(Inv)} round={player.PlayerMovement.isRoundScenario}");
        }

        // ------------------------------------------------------------------ boss

        private void DescribeBoss(Boss boss)
        {
            var agent = boss.GetComponent<UnityEngine.AI.NavMeshAgent>();
            summary.AppendLine($"boss agent: speed={agent.speed.ToString(Inv)} accel={agent.acceleration.ToString(Inv)} angular={agent.angularSpeed.ToString(Inv)} " +
                               $"radius={agent.radius.ToString(Inv)} stopping={agent.stoppingDistance.ToString(Inv)} rotationSpeed={boss.rotationSpeed.ToString(Inv)} " +
                               $"minAttackDistance={boss.minAttackDistance.ToString(Inv)} maxAttackDistance={boss.maxAttackDistance.ToString(Inv)}");
            if (boss.actionSnapshots != null)
                foreach (var a in boss.actionSnapshots)
                    if (a != null)
                        summary.AppendLine($"  action {a.name}: anim={a.anim} score={a.score} recovery={a.recoveryTime.ToString(Inv)} " +
                                           $"dist=[{a.minDist.ToString(Inv)},{a.maxDist.ToString(Inv)}] angle=[{a.minAngle.ToString(Inv)},{a.maxAngle.ToString(Inv)}]");
        }

        private IEnumerator BossTrial(Boss boss, float distance)
        {
            Vector3 bossPos = boss.transform.position;
            Vector3 fwd = boss.transform.forward; fwd.y = 0; fwd.Normalize();
            PlaceStill(new Vector3(bossPos.x + fwd.x * distance, arenaY, bossPos.z + fwd.z * distance));
            BaseHealth health = player.GetComponent<BaseHealth>();
            if (health == null) health = player.GetComponentInParent<BaseHealth>();
            if (health == null) health = player.GetComponentInChildren<BaseHealth>();
            var animator = boss.GetComponentInChildren<Animator>();

            var rows = new StringBuilder("t,bossX,bossZ,bossYaw,dist,clip,state,playerX,playerY,playerZ,playerSpeed,playerHealth\n");
            string lastClip = null;
            float lastHealth = health != null ? health.Health : 0, t0 = Time.fixedTime;
            var events = new StringBuilder();
            float lastSpeed = 0;
            float approachStartDist = distance, firstAttackT = -1;

            while (Time.fixedTime - t0 < bossTrialSeconds)
            {
                yield return new WaitForFixedUpdate();
                float t = Time.fixedTime - t0;
                Vector3 bp = boss.transform.position;
                float dist = Flat(rigid.position - bp);
                string clip = CurrentClip(animator);
                float hp = health != null ? health.Health : 0;
                float speed = Horizontal(rigid.linearVelocity);

                if (clip != lastClip)
                {
                    events.AppendLine($"    t={t.ToString("F2", Inv)} clip {lastClip} -> {clip} (dist {dist.ToString("F2", Inv)})");
                    if (firstAttackT < 0 && clip != null && !IsLocomotion(clip)) firstAttackT = t;
                    lastClip = clip;
                }
                if (hp < lastHealth - 0.001f)
                    events.AppendLine($"    t={t.ToString("F2", Inv)} HIT -{(lastHealth - hp).ToString("F2", Inv)} hp, player speed {lastSpeed.ToString("F2", Inv)} -> {speed.ToString("F2", Inv)} during {clip}");
                lastHealth = hp;
                lastSpeed = speed;

                rows.Append(t.ToString("F3", Inv)).Append(',').Append(bp.x.ToString("F3", Inv)).Append(',').Append(bp.z.ToString("F3", Inv))
                    .Append(',').Append(boss.transform.eulerAngles.y.ToString("F1", Inv)).Append(',').Append(dist.ToString("F3", Inv))
                    .Append(',').Append(clip).Append(',').Append(boss.CurrentState?.GetType().Name)
                    .Append(',').Append(rigid.position.x.ToString("F3", Inv)).Append(',').Append(rigid.position.y.ToString("F3", Inv))
                    .Append(',').Append(rigid.position.z.ToString("F3", Inv)).Append(',').Append(speed.ToString("F3", Inv))
                    .Append(',').Append(hp.ToString("F2", Inv)).Append('\n');
            }

            File.WriteAllText(Path.Combine(outDir, $"live_boss_d{distance.ToString("F0", Inv)}.csv"), rows.ToString());
            summary.AppendLine($"boss trial d={distance.ToString(Inv)}: first non-locomotion clip at t={firstAttackT.ToString("F2", Inv)} s");
            summary.Append(events);
        }

        private static bool IsLocomotion(string clip) =>
            clip.Contains("Idle") || clip.Contains("Walk") || clip.Contains("Rotate");

        private static string CurrentClip(Animator animator)
        {
            if (animator == null) return null;
            var info = animator.GetCurrentAnimatorClipInfo(0);
            if (info.Length == 0) return null;
            AnimationClip best = info[0].clip;
            float w = info[0].weight;
            foreach (var c in info) if (c.weight > w) { best = c.clip; w = c.weight; }
            return best != null ? best.name : null;
        }

        private static void PauseBoss(Boss boss, bool paused)
        {
            boss.enabled = !paused;
            var agent = boss.GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (agent != null && agent.isOnNavMesh) agent.isStopped = paused;
        }

        // --------------------------------------------------------------- helpers

        private struct Sample
        {
            public float t;
            public string phase;
            public Vector3 pos, vel, angVel;
        }

        private IEnumerator Record(List<Sample> into, float t0, float seconds, string phase)
        {
            float end = Time.fixedTime + seconds;
            while (Time.fixedTime < end)
            {
                yield return new WaitForFixedUpdate();
                into.Add(new Sample
                {
                    t = Time.fixedTime - t0, phase = phase,
                    pos = rigid.position, vel = rigid.linearVelocity, angVel = rigid.angularVelocity,
                });
            }
        }

        private static IEnumerator Wait(float seconds)
        {
            float end = Time.fixedTime + seconds;
            while (Time.fixedTime < end) yield return new WaitForFixedUpdate();
        }

        private void PlaceStill(Vector3 position)
        {
            SetMove(Vector2.zero);
            rigid.position = position;
            rigid.transform.position = position;
            rigid.linearVelocity = Vector3.zero;
            rigid.angularVelocity = Vector3.zero;
        }

        private void SetMove(Vector2 move) => movementField?.SetValue(player, move);

        private void WriteCsv(string file, List<Sample> samples)
        {
            var sb = new StringBuilder("t,phase,x,y,z,vx,vy,vz,speedXZ,wx,wy,wz\n");
            foreach (var s in samples)
                sb.Append(s.t.ToString("F4", Inv)).Append(',').Append(s.phase).Append(',')
                  .Append(s.pos.x.ToString("F4", Inv)).Append(',').Append(s.pos.y.ToString("F4", Inv)).Append(',').Append(s.pos.z.ToString("F4", Inv)).Append(',')
                  .Append(s.vel.x.ToString("F4", Inv)).Append(',').Append(s.vel.y.ToString("F4", Inv)).Append(',').Append(s.vel.z.ToString("F4", Inv)).Append(',')
                  .Append(Horizontal(s.vel).ToString("F4", Inv)).Append(',')
                  .Append(s.angVel.x.ToString("F4", Inv)).Append(',').Append(s.angVel.y.ToString("F4", Inv)).Append(',').Append(s.angVel.z.ToString("F4", Inv)).Append('\n');
            File.WriteAllText(Path.Combine(outDir, file), sb.ToString());
        }

        private static float Horizontal(Vector3 v) => new Vector2(v.x, v.z).magnitude;
        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        private static float ReadNetworkFloat(object owner, string field)
        {
            var f = owner.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
            if (f?.GetValue(owner) is Unity.Netcode.NetworkVariable<float> nv) return nv.Value;
            return float.NaN;
        }

        private static PlayerController FindLocalPlayer()
        {
            foreach (var p in FindObjectsByType<PlayerController>(FindObjectsSortMode.None))
                if (p.PlayerMovement != null && p.PlayerMovement.IsOwner) return p;
            var any = FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
            return any.Length > 0 ? any[0] : null;
        }

        private void Finish(string error)
        {
            if (error != null) summary.Insert(0, "ERROR: " + error + "\n");
            LastReport = summary.ToString();
            File.WriteAllText(Path.Combine(outDir, "live_summary.txt"), LastReport);
            Running = false;
            Destroy(this);
        }
    }
}
