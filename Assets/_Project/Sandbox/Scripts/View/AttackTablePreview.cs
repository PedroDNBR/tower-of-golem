using TW.Sandbox.Net;
using UnityEngine;

namespace TW.Sandbox.View
{
    /// <summary>
    /// Draws a baked attack's hitboxes on this object in the Scene view, at edit time, one frame at a
    /// time. This is the tool for answering "did the bake land in the right place?" in isolation - no
    /// play mode, no networking, no facing to confuse things.
    ///
    /// How to use:
    /// 1. Drop this on the boss prefab (or an instance in a scene) and assign the baked asset.
    /// 2. Scrub Frame, or tick Animate Preview to let it loop on its own.
    /// 3. Open the Animation window and scrub the same clip to the matching time. The spheres should
    ///    track the weapon through the swing.
    ///
    /// Spheres are placed from the object's foot and rotated by its yaw, exactly the way the simulation
    /// places them at runtime.
    /// </summary>
    [ExecuteAlways]
    public class AttackTablePreview : MonoBehaviour
    {
        [SerializeField] private AttackTableAsset table;

        [Tooltip("Optional: the baked body, drawn in green so you can see attack and body together.")]
        [SerializeField] private HurtboxSetAsset body;

        [Tooltip("Which baked frame to show (60 per second).")]
        [Min(0)]
        [SerializeField] private int frame;

        [Tooltip("Loop through the frames automatically, so you can see the whole sweep without scrubbing.")]
        [SerializeField] private bool animatePreview = true;

        [Tooltip("Draw only the frames where the hitbox deals damage.")]
        [SerializeField] private bool onlyLiveFrames;

        [Tooltip("Draw the whole sweep at once: every frame's hitboxes layered together. The fastest way " +
                 "to see whether a bake follows the weapon.")]
        [SerializeField] private bool drawWholeSweep;

        [SerializeField] private bool drawFootMarker = true;

        [Header("Read-only")]
        [SerializeField] private string status = "";

        private double lastStep;

        private void Update()
        {
            if (table == null || table.FrameCount == 0)
            {
                status = table == null ? "No AttackTableAsset assigned." : "Asset has 0 frames — re-bake.";
                return;
            }

            int live = 0;
            for (int f = 0; f < table.FrameCount; f++)
                for (int s = 0; s < table.SphereCount; s++)
                    if (table.IsLive(f, s)) live++;

            status = $"{table.FrameCount} frames, {table.SphereCount} spheres, {live} live sphere-frames." +
                     (live == 0 ? "  NOTHING IS EVER LIVE — the bake found no hitbox windows." : "");

            if (!animatePreview) return;

            // Advance on wall-clock so it animates in edit mode too, where Time.deltaTime is unreliable.
            double now = UnityEditorTime();
            if (now - lastStep < 1.0 / 30.0) return;

            lastStep = now;
            frame = (frame + 1) % table.FrameCount;
        }

        private static double UnityEditorTime()
        {
#if UNITY_EDITOR
            return UnityEditor.EditorApplication.timeSinceStartup;
#else
            return Time.timeAsDouble;
#endif
        }

        private void OnDrawGizmos()
        {
            // Edit-time only. During play, SandboxSimView draws the REAL attack state; this preview would
            // sit on top of it, looping through every frame regardless of what the sim is doing, which
            // reads as attack gizmos that are always on and always red.
            if (Application.isPlaying) return;

            Draw();
        }

        private void Draw()
        {
            // Match the sim: origin at the foot, rotated by yaw only.
            Vector3 foot = transform.position;
            Quaternion yaw = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);

            if (body != null)
            {
                Gizmos.color = new Color(0.3f, 1f, 0.4f, 0.55f);
                for (int i = 0; i < body.SphereCount; i++)
                    Gizmos.DrawWireSphere(foot + yaw * body.OffsetFloat(i), body.RadiusFloat(i));
            }

            if (table == null || table.FrameCount == 0) return;

            if (drawFootMarker)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawWireCube(foot, new Vector3(0.2f, 0.02f, 0.2f));
                Gizmos.DrawRay(foot, yaw * Vector3.forward);
            }

            if (drawWholeSweep)
            {
                for (int f = 0; f < table.FrameCount; f++) DrawFrame(f, foot, yaw, faded: true);
                return;
            }

            DrawFrame(Mathf.Clamp(frame, 0, table.FrameCount - 1), foot, yaw, faded: false);
        }

        private void DrawFrame(int f, Vector3 foot, Quaternion yaw, bool faded)
        {
            for (int s = 0; s < table.SphereCount; s++)
            {
                bool live = table.IsLive(f, s);
                if (!live && onlyLiveFrames) continue;

                Vector3 world = foot + yaw * table.LocalOffsetFloat(f, s);
                float radius = table.RadiusFloat(s);
                if (radius <= 0f) continue;

                // Inactive frames stay visible rather than fading into the background - seeing the whole
                // sweep is the point, and an invisible gizmo reads as "the tool is broken".
                Gizmos.color = live
                    ? new Color(1f, 0.15f, 0.15f, faded ? 0.5f : 0.9f)
                    : new Color(0.35f, 0.75f, 1f, faded ? 0.25f : 0.6f);

                Gizmos.DrawWireSphere(world, radius);
                if (live && !faded) Gizmos.DrawSphere(world, radius * 0.25f);
            }
        }
    }
}
