using System.Collections.Generic;
using TW.Sandbox.Net;
using TW.Sandbox.Sim;
using UnityEngine;

namespace TW.Sandbox.View
{
    /// <summary>
    /// Renders the sim, and drives the Animator from it.
    ///
    /// The direction is one way on purpose: the sim decides, the Animator follows. Animation never feeds
    /// back into gameplay - hitboxes come from the baked table, not from bones - so the Animator is free
    /// to blend, drift and run at any frame rate without touching determinism.
    ///
    /// The other half of the split: the simulation snaps to corrected state instantly (it must, it is
    /// the truth) while the visible mesh eases toward it, so a correction reads as drift, not a flicker.
    /// </summary>
    [RequireComponent(typeof(SandboxSimRunner))]
    public class SandboxSimView : MonoBehaviour
    {
        [Header("Prefabs")]
        [SerializeField] private GameObject playerPrefab;
        [Tooltip("Fallback projectile visual, used for any projectile kind not listed below.")]
        [SerializeField] private GameObject projectilePrefab;
        [SerializeField] private GameObject enemyPrefab;


        [Header("Visual smoothing")]
        [Tooltip("How fast the mesh catches up to the simulated position. Higher is snappier and harsher.")]
        [SerializeField] private float smoothing = 18f;

        [Tooltip("Beyond this error the mesh teleports instead of sliding; stops long visible glides.")]
        [SerializeField] private float teleportDistance = 3f;

        [Header("Animation")]
        [Tooltip("Float parameter driven by forward speed. Matches the live AnimatorController.")]
        [SerializeField] private string speedParameter = "vertical";

        [Tooltip("Float parameter driven by sideways speed, if the rig has one.")]
        [SerializeField] private string strafeParameter = "horizontal";

        [Tooltip("How fast the speed that drives the walk/idle blend may change, in m/s per second. The live " +
                 "boss's NavMeshAgent acceleration (8), whose velocity drove its walk blend.")]
        [SerializeField] private float locomotionAcceleration = 8f;

        [Tooltip("Drive the attack animation's playback time from the simulation every tick, instead of " +
                 "letting the Animator run free. This is what keeps the visible sword on top of the " +
                 "baked hitbox: the sim is the clock, the animation follows it.\n\n" +
                 "Turn off only if you would rather have smooth blending than exact alignment.")]
        [SerializeField] private bool lockAttackToSim = true;

        [Header("Debug gizmos")]
        [Tooltip("Draw what the SIMULATION thinks is there. The mesh shows the animation; these spheres " +
                 "show the hitboxes gameplay actually tests. If they disagree, the bake is wrong.\n" +
                 "Needs the Gizmos toggle enabled in the Game view.")]
        [SerializeField] private bool drawGizmos = true;

        [Tooltip("Also draw hitboxes on frames where they deal no damage. Off by default so the attack " +
                 "gizmo only appears while it is actually dealing damage - otherwise the whole sphere " +
                 "cloud shows for the entire swing and reads as 'always active'.")]
        [SerializeField] private bool drawInactiveHitboxes;

        [Tooltip("Log every time a body's visual is created or destroyed. If an enemy is logged over and " +
                 "over while it walks, its Active flag is flickering in the sim - which restarts the " +
                 "animation, since a re-created prefab starts its clips from zero.")]
        [SerializeField] private bool logBodyLifecycle;

        private SandboxSimRunner runner;
        private readonly Dictionary<int, BodyView> views = new Dictionary<int, BodyView>();

        private void Awake() => runner = GetComponent<SandboxSimRunner>();

        private void LateUpdate()
        {
            SimWorld world = runner.ViewWorld;
            if (world == null) return;

            for (int slot = 0; slot < world.Bodies.Length; slot++)
            {
                ref SimBody body = ref world.Bodies[slot];

                // Inactive covers both a despawned body and an unowned player slot (those are deactivated,
                // not just hidden), so there is nothing extra to check - a slot with no owner never renders.
                if (!body.Active)
                {
                    Release(slot);
                    continue;
                }

                BodyView view = Acquire(slot, body);
                if (view == null) continue;

                FollowPosition(view, body);
                DriveAnimator(view, body);
            }
        }

        private void FollowPosition(BodyView view, in SimBody body)
        {
            Transform target = view.Root;

            // A lodged projectile RIDES its host: parent it so it inherits the rolling ball's spin, like a
            // dart stuck in a wheel, instead of hanging static in the air while the player rolls under it.
            // Its POSITION still comes from the sim every frame, snapped, not smoothed and not frozen at
            // parenting time: the sim pulls the blade INTO the ball on impact, while this view was still
            // lerping toward the ball from outside, so freezing it there left the sword hanging in the air
            // beside the player. Cleared the moment the sim says it came free.
            if (body.Kind == BodyKind.Projectile)
            {
                if (body.AttachedTo >= 0 && views.TryGetValue(body.AttachedTo, out BodyView host) && host.Root != null)
                {
                    if (target.parent != host.Root) target.SetParent(host.Root, worldPositionStays: true);
                }
                else if (target.parent != null)
                {
                    target.SetParent(null, worldPositionStays: true);
                }

                // Projectiles are never smoothed: the sim owns the flight, and a lerp here is what once
                // left a struck blade hanging in the air outside the player it had already lodged into.
                PlaceProjectile(target, body);
                return;
            }

            Vector3 simPosition = ToVector(VisualOrigin(body));

            target.position = Vector3.Distance(target.position, simPosition) > teleportDistance
                ? simPosition
                : Vector3.Lerp(target.position, simPosition, 1f - Mathf.Exp(-smoothing * Time.deltaTime));

            // Enemies face where the sim says; the rolling player has no meaningful facing, it spins.
            if (body.Kind == BodyKind.Enemy)
            {
                Vector3 facing = ToVector(body.Facing);
                if (facing.sqrMagnitude > 0.0001f)
                    target.rotation = Quaternion.LookRotation(facing, Vector3.up);
            }
            else
            {
                SpinVisual(target, body);
            }
        }

        /// <summary>
        /// The Animator is told what the sim already decided. An attack is detected as an edge on
        /// AttackId, so it fires once even though the sim holds the id for the whole swing.
        /// </summary>
        private void DriveAnimator(BodyView view, in SimBody body)
        {
            // Preferred path: the sim plays clips directly, with no Animator Controller state machine to
            // fight. This is what keeps the animation from disagreeing with the hitboxes.
            if (view.Driver != null)
            {
                float speed = SimSpeed(view, body);
                int frame = body.AttackId >= 0 ? runner.ViewWorld.Tick - body.AttackStartTick : -1;
                int frameCount = runner.AttackFrameCount(body.AttackId);
                view.Driver.Apply(speed, body.GaitPhase.ToFloat(), body.AttackId, frame, frameCount, Time.deltaTime);

                // Spell glows, sword particles and the sword itself, from the clip's events at this sim frame.
                if (view.Events != null)
                {
                    bool reversed = false;
                    AnimationClip clip = frame >= 0 ? runner.AttackSourceClip(body.AttackId, out reversed) : null;
                    float time = clip == null || frameCount <= 1 ? 0f : (float)frame / frameCount * clip.length;
                    if (reversed) time = clip.length - time;
                    view.Events.Apply(clip, reversed, time, body.Unarmed);
                }
                view.PreviousPosition = view.Root.position;
                return;
            }

            Animator animator = view.Animator;

            if (animator == null)
            {
                // Silence here is what makes "the table is wired but nothing happens" so confusing:
                // the sim runs the attack fine, there is simply nothing to play it on.
                if (body.AttackId >= 0 && !view.WarnedMissingAnimator)
                {
                    view.WarnedMissingAnimator = true;
                    Debug.LogWarning(
                        $"[Sandbox] Body {body.Kind} started attack {body.AttackId} but its prefab has no " +
                        "Animator, so nothing can play. Put the real model (with an Animator + controller) " +
                        "in the prefab assigned on SandboxSimView. The attack itself still works - hitboxes " +
                        "come from the baked table, not from the animation.",
                        this);
                }
                return;
            }

            if (body.AttackId != view.LastAttackId)
            {
                if (body.AttackId >= 0) PlayAttack(animator, body.AttackId);
                view.LastAttackId = body.AttackId;
            }

            // Hold the animation on the frame the simulation is actually evaluating. Without this the
            // Animator drifts - blend-in, a speed multiplier on the state, a dropped frame - and the
            // visible sword ends up somewhere the hitbox is not. It also makes rollback look right:
            // if a correction rewinds the attack, the animation rewinds with it.
            if (lockAttackToSim && body.AttackId >= 0) SyncAttackTime(animator, body);

            if (view.HasSpeedParameter)
            {
                Vector3 velocity = body.Kind == BodyKind.Enemy
                    ? (view.Root.position - view.PreviousPosition) / Mathf.Max(Time.deltaTime, 0.0001f)
                    : ToVector(body.Velocity);

                Vector3 local = view.Root.InverseTransformDirection(velocity);
                animator.SetFloat(view.SpeedHash, local.z);

                if (view.HasStrafeParameter) animator.SetFloat(view.StrafeHash, local.x);
            }

            view.PreviousPosition = view.Root.position;
        }

        /// <summary>
        /// Horizontal speed from the SIM, measured per sim tick and held between ticks. Measuring the
        /// smoothed transform per render frame aliased against the 60 Hz tick (some frames advance no tick,
        /// some two), so near the walk threshold the speed flipped above and below it frame to frame and the
        /// legs chattered between idle and walk - measured: 118 walk-blend reversals in 75 s.
        /// </summary>
        private float SimSpeed(BodyView view, in SimBody body)
        {
            int tick = runner.ViewWorld.Tick;
            Vector3 position = ToVector(body.Position);

            // First sight, a rollback rewinding the tick, or a long gap: no meaningful delta yet.
            if (view.SpeedTick < 0 || tick < view.SpeedTick || tick - view.SpeedTick > SimConfig.TicksPerSecond / 4)
            {
                view.SpeedTick = tick;
                view.SpeedSample = position;
                view.SimSpeed = 0f;
                return view.AnimSpeed;
            }

            if (tick > view.SpeedTick)
            {
                Vector3 moved = position - view.SpeedSample;
                moved.y = 0f;
                view.SimSpeed = moved.magnitude * SimConfig.TicksPerSecond / (tick - view.SpeedTick);
                view.SpeedTick = tick;
                view.SpeedSample = position;
            }

            // The live walk blend follows the NavMeshAgent's velocity, which cannot change faster than the
            // agent's acceleration (8 m/s2 on the FireGuardian). Following the sim's speed the same way keeps
            // a one-tick stall (pressing into a player, the tick between a move's end and the first step)
            // from dipping the legs toward idle for a frame or two. Picture only; the sim is untouched.
            view.AnimSpeed = Mathf.MoveTowards(view.AnimSpeed, view.SimSpeed, locomotionAcceleration * Time.deltaTime);
            return view.AnimSpeed;
        }

        /// <summary>
        /// The name comes from the baked asset itself, the way the live ActionSnapshot.anim did - so
        /// baking a clip is the whole setup, with no second list to keep in sync.
        /// </summary>
        private void PlayAttack(Animator animator, int attackId)
        {
            string state = runner.AttackStateName(attackId);

            if (string.IsNullOrEmpty(state))
            {
                Debug.LogWarning(
                    $"[Sandbox] Attack {attackId} started but its baked asset has no state name. " +
                    "Set 'State Name' on the AttackTableAsset (it defaults to the baked clip's name).",
                    this);
                return;
            }

            if (!HasState(animator, state))
            {
                Debug.LogWarning(
                    $"[Sandbox] Attack {attackId} wants Animator state '{state}', which this controller " +
                    "does not have. CrossFade would do nothing silently. Rename the state, or set " +
                    "'State Name' on the AttackTableAsset to match one that exists.",
                    this);
                return;
            }

            animator.CrossFade(state, runner.AttackBlendTime(attackId));
        }

        /// <summary>
        /// Pins the attack state's playback to the simulation's frame. The sim's tick is the clock for
        /// gameplay, so it has to be the clock for the picture of that gameplay too.
        /// </summary>
        private void SyncAttackTime(Animator animator, in SimBody body)
        {
            SimWorld world = runner.ViewWorld;
            if (world == null) return;

            int frameCount = runner.AttackFrameCount(body.AttackId);
            if (frameCount <= 0) return;

            string state = runner.AttackStateName(body.AttackId);
            if (string.IsNullOrEmpty(state) || !HasState(animator, state)) return;

            int frame = world.Tick - body.AttackStartTick;
            if (frame < 0 || frame >= frameCount) return;

            float normalized = (float)frame / frameCount;
            animator.Play(Animator.StringToHash(state), 0, normalized);

            // Play() only queues the state; without this the pose still shows last frame's time.
            animator.Update(0f);
        }

        private static bool HasState(Animator animator, string state)
        {
            int hash = Animator.StringToHash(state);

            for (int layer = 0; layer < animator.layerCount; layer++)
                if (animator.HasState(layer, hash)) return true;

            return false;
        }

        /// <summary>Spin is cosmetic only. The sim never stores orientation, which is why it needs no trig.</summary>
        private static void SpinVisual(Transform view, in SimBody body)
        {
            Vector3 angular = ToVector(body.AngularVelocity);
            float speed = angular.magnitude;
            if (speed <= 0.0001f) return;

            view.Rotate(angular / speed, speed * Mathf.Rad2Deg * Time.deltaTime, Space.World);
        }

        private BodyView Acquire(int slot, in SimBody body)
        {
            if (views.TryGetValue(slot, out BodyView existing) && existing.Root != null) return existing;

            GameObject prefab = body.Kind switch
            {
                BodyKind.Player => playerPrefab,
                BodyKind.Projectile => ProjectilePrefabFor(body.ProjectileKind),
                BodyKind.Enemy => enemyPrefab,
                _ => null,
            };

            if (prefab == null) return null;

            GameObject instance = Instantiate(prefab, ToVector(VisualOrigin(body)), Quaternion.identity);

            // The sim owns every projectile's motion, so silence any gameplay mover that ships on the prefab
            // (the live thrown-sword prefab carries a Projectile that translates itself, and a collider
            // stopper). Leaving them on would fight FollowPosition. Lets you drop a real spell prefab straight
            // into the mapping without stripping it first.
            if (body.Kind == BodyKind.Projectile) DisableSelfMovers(instance);

            // Only scale the plain-sphere placeholders; a real rig is already the right size.
            var view = new BodyView(instance.transform, speedParameter, strafeParameter);

            // A Playables rig with no hand-kept clip list gets the runner's: ids then always match the sim.
            if (view.Driver != null && view.Driver.NeedsAttackClips) view.Driver.UseAttackClips(runner.BuildAttackClips());
            if (view.Animator == null) instance.transform.localScale = Vector3.one * body.Radius.ToFloat() * 2f;

            if (body.Kind == BodyKind.Player) BindPlayerCamera(instance, slot);

            views[slot] = view;

            if (logBodyLifecycle)
                Debug.Log($"[Sandbox] created visual for {body.Kind} slot {slot} at {Time.time:F2}s", this);

            return view;
        }

        /// <summary>
        /// The prefab for this kind, taken from the SAME asset the simulation read its size from, so the
        /// model and the shape that collides are two halves of one authored thing. Falls back to the plain
        /// Projectile Prefab when a kind has no config or no model.
        /// </summary>
        private GameObject ProjectilePrefabFor(ProjectileKind kind) =>
            runner.ProjectilePrefabFor(kind) ?? projectilePrefab;

        /// <summary>
        /// Turns off any gameplay component that would move or stop the projectile on its own - the sim is
        /// the sole writer of position. The model, particles and audio are left untouched, so a live spell
        /// prefab drops into the mapping as-is.
        /// </summary>
        private static void DisableSelfMovers(GameObject instance)
        {
            foreach (Projectile mover in instance.GetComponentsInChildren<Projectile>(true)) mover.enabled = false;
            foreach (StopProjectileWhenCollide stop in instance.GetComponentsInChildren<StopProjectileWhenCollide>(true))
                stop.enabled = false;

            // A live spell prefab also deals its own damage, times itself out into the live pool and dies on
            // contact. The sim does all of that now, so only the picture (and GrowSizeOvertime's swell, which
            // the sim's radius mirrors) is left running.
            foreach (DealDamageWhenTrigger dealer in instance.GetComponentsInChildren<DealDamageWhenTrigger>(true)) dealer.enabled = false;
            foreach (DestroyOnTime timer in instance.GetComponentsInChildren<DestroyOnTime>(true)) timer.enabled = false;
            foreach (DestroyOnContact contact in instance.GetComponentsInChildren<DestroyOnContact>(true)) contact.enabled = false;
            foreach (Collider collider in instance.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            // Placed by the sim every frame: PhysX must not drag it around between frames.
            foreach (Rigidbody rigidbody in instance.GetComponentsInChildren<Rigidbody>(true))
            {
                rigidbody.isKinematic = true;
                rigidbody.useGravity = false;
            }
        }


        /// <summary>Pivot-to-tip distance, straight from the projectile's config.</summary>
        private float TipOffsetFor(ProjectileKind kind) => runner.ProjectileTipOffset(kind);

        /// <summary>
        /// Points a projectile along its flight and puts its TIP where the simulation says the projectile
        /// is. A lodged blade has no velocity, so it keeps the heading it struck with - which is what makes
        /// it stand in the ground at the angle it came in.
        /// </summary>
        private void PlaceProjectile(Transform target, in SimBody body)
        {
            Vector3 velocity = ToVector(body.Velocity);
            if (velocity.sqrMagnitude > 0.0001f)
                target.rotation = Quaternion.LookRotation(velocity, Vector3.up);

            target.position = ToVector(body.Position) - target.forward * TipOffsetFor(body.ProjectileKind);
        }

        /// <summary>
        /// A player prefab can carry a <see cref="SandboxPlayerCamera"/>. Since players spawn in body slot
        /// == owner, the local one is slot == runner.LocalOwner: switch its camera on and follow it, and
        /// remove every other player's so there is exactly one live camera.
        /// </summary>
        private void BindPlayerCamera(GameObject instance, int slot)
        {
            var camera = instance.GetComponentInChildren<SandboxPlayerCamera>(true);
            if (camera == null) return;

            if (slot == runner.LocalOwner) camera.Follow(instance.transform);
            else Destroy(camera.gameObject);
        }

        private void Release(int slot)
        {
            if (!views.TryGetValue(slot, out BodyView view)) return;

            if (view.Root != null) Destroy(view.Root.gameObject);
            views.Remove(slot);

            if (logBodyLifecycle)
                Debug.Log($"[Sandbox] destroyed visual for slot {slot} at {Time.time:F2}s (body went inactive)", this);
        }

        /// <summary>
        /// Where the prefab's pivot belongs. A character model is pivoted at its feet, so it goes at the
        /// foot point - the same ground-referenced origin the bakers record hitboxes from. Drawing it at
        /// the body centre instead floats the whole boss one radius up, which reads as "the hitboxes are
        /// sunk into the floor" when in fact the mesh is the thing in the wrong place.
        ///
        /// A rolling ball is pivoted at its centre, so it stays on the body position.
        /// </summary>
        private static FixVector3 VisualOrigin(in SimBody body) =>
            body.Kind == BodyKind.Enemy ? SimWorld.FootPoint(body) : body.Position;

        private static Vector3 ToVector(FixVector3 v) => new Vector3(v.X.ToFloat(), v.Y.ToFloat(), v.Z.ToFloat());

        // ---- Gizmos: drawn straight from the simulation, never from the rendered mesh ----

        private void OnDrawGizmos()
        {
            if (!drawGizmos) return;
            if (runner == null) runner = GetComponent<SandboxSimRunner>();

            SimWorld world = runner != null ? runner.ViewWorld : null;
            if (world == null) return; // not playing

            for (int slot = 0; slot < world.Bodies.Length; slot++)
            {
                ref SimBody body = ref world.Bodies[slot];
                if (!body.Active) continue;

                Gizmos.color = body.Kind switch
                {
                    BodyKind.Player => new Color(0.3f, 0.7f, 1f, 0.6f),
                    BodyKind.Enemy => new Color(1f, 0.5f, 0.2f, 0.6f),
                    _ => new Color(1f, 1f, 0.3f, 0.7f),
                };

                // While attacking, draw the per-frame body if the attack baked one, so you can see the
                // hurtbox follow the swing. Otherwise the static body, or a bare sphere.
                if (TryDrawAttackHurtbox(world, body)) { }
                else
                {
                    HurtboxSet hurtbox = world.Hurtboxes.Get(body.HurtboxId);
                    if (hurtbox != null && hurtbox.Spheres.Length > 0) DrawHurtbox(body, hurtbox);
                    else Gizmos.DrawWireSphere(ToVector(body.Position), body.Radius.ToFloat());
                }

                if (body.Kind == BodyKind.Enemy) DrawEnemyIntent(body);
                if (body.Kind == BodyKind.Projectile) DrawProjectileBlade(world, body);
                if (body.AttackId >= 0) DrawAttackHitboxes(world, body);
            }
        }

        /// <summary>
        /// What the SIMULATION thinks a thrown blade is, so it can be compared against the model on screen.
        /// The sim tracks only a small sphere at the TIP; the blade itself is a length trailing behind it,
        /// and the shapes that actually collide are drawn separately:
        ///   yellow  - the tip sphere the sim moves and lodges
        ///   white   - the blade, tip to hilt (should sit on the model)
        ///   red     - what actually collides: the ground-probe at the far end when lodged in a player,
        ///             or the standing-proud obstacle when lodged in scenery
        ///   grey    - the surface the blade is buried in, so it is obvious how much is under it
        /// If the white line does not lie along the model, gameplay and the picture disagree - the fix is
        /// to match SimConfig.SwordBladeLength to the view's per-prefab tipOffset.
        /// </summary>
        private void DrawProjectileBlade(SimWorld world, in SimBody body)
        {
            if (body.ProjectileKind != ProjectileKind.Sword) return;

            Vector3 tip = ToVector(body.Position);
            float bladeLength = SimConfig.SwordBladeLength.ToFloat();

            // Which way the blade trails back from its tip, and how far past the struck surface the tip is.
            // The blade's own axis, the same one gameplay uses - NOT the radial attach offset, which points
            // somewhere else entirely on an off-centre hit and used to draw this line askew of the model.
            Vector3 back = ToVector(body.BladeDirection);
            float embedDepth =
                body.StuckToWorld ? SimConfig.SwordEmbedDepth.ToFloat() :
                body.AttachedTo >= 0 ? SimConfig.SwordBodyEmbedDepth.ToFloat() : 0f;

            if (back.sqrMagnitude < 0.0001f) back = -ToVector(body.Velocity).normalized;
            if (back.sqrMagnitude < 0.0001f) back = Vector3.up;
            back = back.normalized;

            Gizmos.color = new Color(1f, 1f, 0.3f, 0.9f);
            Gizmos.DrawWireSphere(tip, body.Radius.ToFloat());

            Gizmos.color = Color.white;
            Gizmos.DrawLine(tip, tip + back * bladeLength);

            bool lodged = body.StuckToWorld || body.AttachedTo >= 0;
            if (lodged)
            {
                // Where the struck surface is, so the buried length is visible at a glance. The gap between
                // this and the yellow tip IS the embed depth knob.
                Vector3 surface = tip + back * embedDepth;
                Gizmos.color = new Color(0.6f, 0.6f, 0.6f, 0.8f);
                Gizmos.DrawWireCube(surface, new Vector3(0.6f, 0.01f, 0.6f));
            }

            if (body.StuckToWorld)
            {
                // The part left standing above the surface - this is what a player collides with.
                float standing = bladeLength - embedDepth;
                if (standing > 0f)
                {
                    Gizmos.color = new Color(1f, 0.15f, 0.15f, 0.85f);
                    Gizmos.DrawWireSphere(tip + back * (embedDepth + standing * 0.5f), standing * 0.5f);
                }
            }
            else if (body.AttachedTo >= 0 && body.AttachedTo < world.Bodies.Length)
            {
                // Lodged in a player: the far end is the bit that probes the floor and drags the roll.
                Gizmos.color = new Color(1f, 0.15f, 0.15f, 0.85f);
                Gizmos.DrawWireSphere(tip + back * bladeLength, SimConfig.SwordRadius.ToFloat());
            }
        }

        private static void DrawHurtbox(in SimBody body, HurtboxSet hurtbox)
        {
            FixVector3 foot = SimWorld.FootPoint(body);
            var basis = new FixBasis(body.Facing);

            // Walking body follows the gait cycle, same as the collision reads it.
            bool useGait = hurtbox.HasGait;

            for (int i = 0; i < hurtbox.Spheres.Length; i++)
            {
                FixVector3 offset = useGait ? hurtbox.GaitOffset(body.GaitPhase, i) : hurtbox.Spheres[i].Offset;
                Gizmos.DrawWireSphere(
                    ToVector(basis.TransformPoint(foot, offset)),
                    hurtbox.Spheres[i].Radius.ToFloat());
            }
        }

        /// <summary>Draws the per-frame attack body, rebuilt exactly the way the sim collides against it.</summary>
        private static bool TryDrawAttackHurtbox(SimWorld world, in SimBody body)
        {
            if (body.AttackId < 0) return false;

            AttackTable table = world.Attacks.Get(body.AttackId);
            if (table == null || !table.HasHurtbox) return false;

            int frame = world.Tick - body.AttackStartTick;
            if (table.IsFinished(frame)) return false;

            FixVector3 foot = SimWorld.FootPoint(body);
            var basis = new FixBasis(body.Facing);

            for (int i = 0; i < table.HurtboxSphereCount; i++)
            {
                Gizmos.DrawWireSphere(
                    ToVector(basis.TransformPoint(foot, table.HurtboxOffset(frame, i))),
                    table.HurtboxRadius(i).ToFloat());
            }

            return true;
        }

        private void DrawEnemyIntent(in SimBody body)
        {
            Vector3 from = ToVector(body.Position);

            Gizmos.color = new Color(1f, 0.5f, 0.2f, 0.8f);
            Gizmos.DrawRay(from, ToVector(body.Facing) * (body.Radius.ToFloat() + 1f));

            if (!body.HasMoveTarget) return;

            Vector3 to = ToVector(body.MoveTarget);
            Gizmos.color = new Color(1f, 0.5f, 0.2f, 0.35f);
            Gizmos.DrawLine(from, to);
            Gizmos.DrawWireCube(to, Vector3.one * 0.25f);
        }

        /// <summary>
        /// Rebuilds the hitboxes exactly the way SimWorld does, from the same table and facing, so what
        /// is drawn is what the simulation is really testing against.
        /// </summary>
        private void DrawAttackHitboxes(SimWorld world, in SimBody body)
        {
            AttackTable table = world.Attacks.Get(body.AttackId);
            if (table == null) return;

            int frame = world.Tick - body.AttackStartTick;
            if (table.IsFinished(frame)) return;

            var basis = new FixBasis(body.Facing);
            FixVector3 footPoint = SimWorld.FootPoint(body);

            for (int sphere = 0; sphere < table.SphereCount; sphere++)
            {
                bool live = table.IsLive(frame, sphere);
                if (!live && !drawInactiveHitboxes) continue;

                Vector3 centre = ToVector(basis.TransformPoint(footPoint, table.LocalOffset(frame, sphere)));
                float radius = table.Radius(sphere).ToFloat();

                Gizmos.color = live ? new Color(1f, 0.15f, 0.15f, 0.7f) : new Color(0.5f, 0.5f, 0.5f, 0.25f);
                Gizmos.DrawWireSphere(centre, radius);

                if (live) Gizmos.DrawSphere(centre, radius * 0.25f);
            }
        }

        /// <summary>Per-body presentation state; keeps the Animator lookups out of the per-frame path.</summary>
        private sealed class BodyView
        {
            public readonly Transform Root;
            public readonly Animator Animator;
            public readonly SandboxAnimationDriver Driver;
            public readonly SandboxEventObjects Events;
            public readonly int SpeedHash;
            public readonly int StrafeHash;
            public readonly bool HasSpeedParameter;
            public readonly bool HasStrafeParameter;

            public int LastAttackId = -1;
            public Vector3 PreviousPosition;
            public bool WarnedMissingAnimator;

            // Sim-tick speed sampling for the locomotion blend (see SimSpeed).
            public int SpeedTick = -1;
            public Vector3 SpeedSample;
            public float SimSpeed;
            public float AnimSpeed;

            public BodyView(Transform root, string speedParameter, string strafeParameter)
            {
                Root = root;
                PreviousPosition = root.position;

                Animator = root.GetComponentInChildren<Animator>();
                if (Animator == null) return;

                // If a Playables driver is anywhere on the rig, it takes over completely; the
                // Controller-poking path below is only a fallback for prefabs that do not have one.
                // Searched across the whole prefab so it does not matter which object it sits on.
                Driver = Root.GetComponentInChildren<SandboxAnimationDriver>();
                Events = Root.GetComponentInChildren<SandboxEventObjects>();

                // The sim owns position, including the root motion it baked from this very clip. Leaving
                // the Animator to also apply root motion would make two things move one object - the
                // exact "one writer" rule the whole design rests on - so it is forced off here rather
                // than left as a checkbox somebody has to remember.
                Animator.applyRootMotion = false;

                SpeedHash = Animator.StringToHash(speedParameter);
                StrafeHash = Animator.StringToHash(strafeParameter);
                HasSpeedParameter = HasParameter(Animator, speedParameter);
                HasStrafeParameter = HasParameter(Animator, strafeParameter);
            }

            private static bool HasParameter(Animator animator, string name)
            {
                if (string.IsNullOrEmpty(name)) return false;

                foreach (AnimatorControllerParameter parameter in animator.parameters)
                    if (parameter.name == name) return true;

                return false;
            }
        }
    }
}
