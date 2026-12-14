using TW.Sandbox.Sim;
using TW.Sandbox.View;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TW.Sandbox.Net
{
    /// <summary>
    /// Samples the existing PlayerInput bindings and converts to fixed point once, at the boundary.
    /// Float never gets past this line: the raw longs are what travel and what the server replays.
    /// </summary>
    [RequireComponent(typeof(SandboxSimRunner))]
    public class SandboxInputSource : MonoBehaviour, ISandboxInputSource
    {
        // Aim wants finer steps than the stick: a mouse points continuously, so a coarse grid would show
        // as the shot snapping between a few angles. Still quantised, to kill sub-pixel churn.
        private const int AimSteps = 1024;

        // Cursor sitting on top of the player: no meaningful direction, so do not aim (avoids spin jitter).
        private const float AimDeadzoneSqr = 0.0004f; // (0.02 m)^2

        // Padding on an enemy's body sphere so the cursor snaps to it a little before touching the edge -
        // approximates the hurtbox being larger than the collision sphere and makes aiming forgiving.
        private const float EnemyAimAssist = 0.3f;

        private PlayerInput playerInput;
        private SandboxSimRunner runner;

        private Vector2 movement;
        private bool jumpQueued;
        private bool dashQueued;
        private bool fireQueued;

        private void Awake() => runner = GetComponent<SandboxSimRunner>();

        private void OnEnable()
        {
            if (playerInput == null)
            {
                playerInput = new PlayerInput();
                playerInput.Motion.Movement.performed += ctx => movement = ctx.ReadValue<Vector2>();
                playerInput.Motion.Movement.canceled += _ => movement = Vector2.zero;
                playerInput.Motion.Jump.performed += _ => jumpQueued = true;
                playerInput.Motion.Dash.performed += _ => dashQueued = true;
                playerInput.Actions.PrimarySpell.performed += _ => fireQueued = true;
            }
            playerInput.Enable();
        }

        private void OnDisable() => playerInput?.Disable();

        /// <summary>Called once per network tick. Queued one-shots are consumed so none are lost or doubled.</summary>
        public SimInput Read()
        {
            Vector2 aim = ReadAim();

            var input = new SimInput
            {
                MoveX = Quantize(movement.x),
                MoveY = Quantize(movement.y),
                AimX = Quantize(aim.x, AimSteps),
                AimY = Quantize(aim.y, AimSteps),
                Jump = jumpQueued,
                Dash = dashQueued,
                Fire = fireQueued,
            };

            jumpQueued = false;
            dashQueued = false;
            fireQueued = false;

            return input;
        }

        /// <summary>
        /// The world-XZ direction the player is aiming, as a unit (x, z). Mirrors the live game's
        /// PlayerSpell.AimToPosition, which raycasts the mouse against a layer that holds both the ground
        /// and the enemies: hovering an enemy aims at IT, otherwise aim at the ground point under the
        /// cursor. Returns zero when there is no mouse or no live camera yet - the sim then fires along the
        /// steering direction, exactly as it did before aim existed. All of this is float and local-only;
        /// Read quantises the result into the deterministic input.
        /// </summary>
        private Vector2 ReadAim()
        {
            SandboxPlayerCamera cam = SandboxPlayerCamera.Local;
            if (cam == null || cam.Lens == null || cam.Target == null || Mouse.current == null)
                return Vector2.zero;

            Vector3 origin = cam.Target.position;
            Ray ray = cam.Lens.ScreenPointToRay(Mouse.current.position.ReadValue());

            // Enemies win over the floor: if the cursor is over one, lock onto its centre so the shot goes
            // at the hitbox, not the ground behind it.
            if (TryAimAtEnemy(ray, origin, out Vector2 enemyAim)) return enemyAim;

            // Otherwise intersect the mouse ray with the horizontal plane through the player - the ground
            // point under the cursor - the same "aim at where the ray hits the floor" the live spell does.
            var ground = new Plane(Vector3.up, origin);
            if (!ground.Raycast(ray, out float distance)) return Vector2.zero;

            return Flat(ray.GetPoint(distance) - origin);
        }

        /// <summary>
        /// Ray-vs-sphere against every enemy, in float and read from the rendered sim (so you aim at where
        /// you SEE the enemy). The sphere is the enemy's baked hurtbox BOUNDING sphere - the whole body
        /// volume the gizmos draw - not the small collision sphere, so hovering a big boss actually locks
        /// on. Picks the nearest enemy the ray pierces and returns the direction to its centre. Only this
        /// local result is quantised into the input - the sim never does this raycast - so determinism
        /// holds: both peers fire along the same direction the owner chose.
        /// </summary>
        private bool TryAimAtEnemy(Ray ray, Vector3 origin, out Vector2 dir)
        {
            dir = default;

            SimWorld world = runner != null ? runner.ViewWorld : null;
            if (world == null) return false;

            float bestT = float.MaxValue;
            int bestBody = -1;

            SimBody[] bodies = world.Bodies;
            for (int i = 0; i < bodies.Length; i++)
            {
                if (!bodies[i].Active || bodies[i].Kind != BodyKind.Enemy) continue;

                EnemyAimSphere(world, bodies[i], out Vector3 centre, out float radius);

                Vector3 oc = ray.origin - centre;
                float b = Vector3.Dot(oc, ray.direction);
                float c = Vector3.Dot(oc, oc) - radius * radius;
                float disc = b * b - c;
                if (disc < 0f) continue;

                float sqrt = Mathf.Sqrt(disc);
                float t = -b - sqrt;
                if (t < 0f) t = -b + sqrt; // camera inside the sphere: take the far side
                if (t < 0f || t >= bestT) continue; // behind the camera, or farther than one already found

                bestT = t;
                bestBody = i;
            }

            if (bestBody < 0) return false;

            Vector3 enemy = new Vector3(
                bodies[bestBody].Position.X.ToFloat(), origin.y, bodies[bestBody].Position.Z.ToFloat());
            dir = Flat(enemy - origin);
            return dir != Vector2.zero;
        }

        /// <summary>
        /// The sphere the aim ray tests an enemy against: its baked hurtbox bounding sphere (foot-anchored,
        /// covering the whole body the gizmos show). Falls back to the plain collision sphere for a body
        /// that has no baked hurtbox. This is the fix for "can't aim at the boss" - the collision radius is
        /// far smaller than the visible enemy, so testing it alone almost always missed.
        /// </summary>
        private static void EnemyAimSphere(SimWorld world, in SimBody body, out Vector3 centre, out float radius)
        {
            HurtboxSet hurtbox = world.Hurtboxes.Get(body.HurtboxId);
            if (hurtbox != null && hurtbox.Spheres.Length > 0)
            {
                FixVector3 c = SimWorld.FootPoint(body) + FixVector3.Up * hurtbox.BoundingHeight;
                centre = new Vector3(c.X.ToFloat(), c.Y.ToFloat(), c.Z.ToFloat());
                radius = hurtbox.BoundingRadius.ToFloat() + EnemyAimAssist;
                return;
            }

            centre = new Vector3(body.Position.X.ToFloat(), body.Position.Y.ToFloat(), body.Position.Z.ToFloat());
            radius = body.Radius.ToFloat() + EnemyAimAssist;
        }

        /// <summary>Drops Y and normalises to a unit (x, z), or zero if too short to have a direction.</summary>
        private static Vector2 Flat(Vector3 v)
        {
            v.y = 0f;
            if (v.sqrMagnitude < AimDeadzoneSqr) return Vector2.zero;
            v.Normalize();
            return new Vector2(v.x, v.z);
        }

        /// <summary>
        /// Snaps an axis to 1/steps. Keeps the wire small and stops imperceptible analog noise from
        /// counting as a different input, which would trigger pointless corrections.
        /// </summary>
        private static Fix64 Quantize(float axis, int steps = 64)
        {
            int quantized = Mathf.RoundToInt(Mathf.Clamp(axis, -1f, 1f) * steps);
            return Fix64.FromInt(quantized) / Fix64.FromInt(steps);
        }
    }
}
