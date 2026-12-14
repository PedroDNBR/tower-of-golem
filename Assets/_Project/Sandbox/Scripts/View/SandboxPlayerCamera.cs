using UnityEngine;

namespace TW.Sandbox.View
{
    /// <summary>
    /// Top-down-ish follow camera for the LOCAL player - the sandbox version of the live PlayerCamera,
    /// minus the round-arena facing and the occlusion fade (ignored for now).
    ///
    /// Same shape as the old prefab: it lives on a child of the player prefab and is instantiated with the
    /// player. SandboxSimView calls <see cref="Follow"/> on the local player's instance and removes it from
    /// everyone else's, so exactly one camera - yours - is ever live.
    ///
    /// On Follow it DETACHES from the player root, then tracks the player's POSITION only. The rolling ball
    /// spins its own transform for show; a camera parented to it would spin with it. Detaching keeps the
    /// view steady and the tilt fixed.
    /// </summary>
    public class SandboxPlayerCamera : MonoBehaviour
    {
        [Tooltip("Metres above the player the camera frames.")]
        [SerializeField] private float height = 8.9f;

        [Tooltip("Metres the camera sits back from the player, along -Z.")]
        [SerializeField] private float distance = 18.9f;

        [Tooltip("Downward tilt in degrees. About atan(height / distance) points it at the player.")]
        [SerializeField] private float tiltDown = 25f;

        [Tooltip("How fast the camera eases toward the player. Higher is tighter.")]
        [SerializeField] private float followSpeed = 10f;

        private Transform target;
        private Camera lens;

        /// <summary>
        /// The one camera currently following the local player, or null before it exists. The input source
        /// reads it to turn the mouse position into an aim direction - it needs this camera's projection and
        /// the player it frames, and there is only ever one live (remote players' cameras are destroyed).
        /// </summary>
        public static SandboxPlayerCamera Local { get; private set; }

        /// <summary>The camera doing the projection, for mouse-to-world raycasts.</summary>
        public Camera Lens => lens != null ? lens : (lens = GetComponent<Camera>());

        /// <summary>The player this camera frames - the origin an aim direction points away from.</summary>
        public Transform Target => target;

        /// <summary>Begin following the local player. Detaches so the ball's cosmetic spin cannot rotate us.</summary>
        public void Follow(Transform playerRoot)
        {
            target = playerRoot;
            Local = this;
            transform.SetParent(null, worldPositionStays: true);

            transform.position = DesiredPosition(playerRoot.position);
            transform.rotation = Quaternion.Euler(tiltDown, 0f, 0f);
        }

        private void OnDestroy()
        {
            if (Local == this) Local = null;
        }

        private void LateUpdate()
        {
            if (target == null)
            {
                // The player it followed despawned; clean up with it (we detached, so nothing else will).
                Destroy(gameObject);
                return;
            }

            transform.position = Vector3.Lerp(
                transform.position,
                DesiredPosition(target.position),
                1f - Mathf.Exp(-followSpeed * Time.deltaTime));

            transform.rotation = Quaternion.Euler(tiltDown, 0f, 0f);
        }

        private Vector3 DesiredPosition(Vector3 playerPos) =>
            playerPos + new Vector3(0f, height, -distance);
    }
}
