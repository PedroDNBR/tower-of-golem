using System.Collections.Generic;
using UnityEngine;

namespace TW
{
    public class PlayerCamera : MonoBehaviour
    {
        private const float OcclusionRayDistance = 999f;
        private const float CameraFollowSpeed = 10f;
        private const float CameraMinHeight = 0.5f;
        private const float CameraMaxHeight = 40f;

        [SerializeField] private float cameraHeight = 8.9f;
        [SerializeField] private float cameraDistance = -18.9f;
        [SerializeField] public Transform cameraPivot;
        [SerializeField] private Transform cameraHolder;
        [SerializeField] private Transform cameraTransform;
        [SerializeField] private Vector3 cameraRotation;

        [SerializeField] private Camera playerCamera;

        public Camera PlayerCameraObj { get => playerCamera; set => playerCamera = value; }

        public Vector3 OverrideCameraPosition;

        public bool isRoundScenario = true;

        private readonly List<ChangeMaterialWhenObjectIsBehind> transparentItems = new();
        private readonly List<ChangeMaterialWhenObjectIsBehind> stillOccluding = new();

        private void Start()
        {
            if (cameraTransform == null || cameraPivot == null) return;

            cameraHolder.eulerAngles = cameraRotation;
            cameraPivot.position = GetPivotTargetPosition();
            cameraHolder.position += new Vector3(0, 0, cameraDistance);
        }

        private void LateUpdate()
        {
            if (cameraTransform == null) return;

            if (isRoundScenario) FaceArenaCenter();

            cameraPivot.position = Vector3.Lerp(
                cameraPivot.position, GetPivotTargetPosition(), Time.deltaTime * CameraFollowSpeed);

            ClampToLevelBounds();
        }

        private Vector3 GetPivotTargetPosition() =>
            new Vector3(transform.position.x, transform.position.y + cameraHeight, transform.position.z);

        private void FaceArenaCenter()
        {
            Vector3 direction = Vector3.zero - transform.position;
            if (direction == Vector3.zero) return;

            cameraPivot.eulerAngles = new Vector3(
                cameraPivot.eulerAngles.x,
                Quaternion.LookRotation(direction).eulerAngles.y,
                cameraPivot.eulerAngles.z
            );
        }

        private void ClampToLevelBounds()
        {
            if (LevelManager.instance == null) return;

            Vector3 clampPosition = cameraHolder.position;
            clampPosition.x = Mathf.Clamp(
                clampPosition.x, LevelManager.instance.cameraClamp.x, LevelManager.instance.cameraClamp.y);
            clampPosition.y = Mathf.Clamp(clampPosition.y, CameraMinHeight, CameraMaxHeight);

            cameraHolder.position = clampPosition;
        }

        public void ResetCamera() => cameraHolder.localPosition = Vector3.zero;

        /// <summary>Fades anything sitting between the camera and the player, and restores whatever moved out of the way.</summary>
        public void SetMaterialToTransparentWhenInFrontOfPlayer()
        {
            Vector3 toPlayer = transform.position - playerCamera.transform.position;
            RaycastHit[] hits = Physics.RaycastAll(
                playerCamera.transform.position, toPlayer.normalized, OcclusionRayDistance);

            stillOccluding.Clear();
            for (int i = 0; i < hits.Length; i++)
            {
                var changeMat = hits[i].collider.GetComponent<ChangeMaterialWhenObjectIsBehind>();
                if (changeMat == null) continue;

                stillOccluding.Add(changeMat);
                if (transparentItems.Contains(changeMat)) continue;

                changeMat.ChangeToTransparentMaterial();
                changeMat.gameObject.layer = LayerMask.NameToLayer("Default");
                transparentItems.Add(changeMat);
            }

            for (int i = transparentItems.Count - 1; i >= 0; i--)
            {
                ChangeMaterialWhenObjectIsBehind item = transparentItems[i];
                if (item != null && stillOccluding.Contains(item)) continue;

                if (item != null)
                {
                    item.ChangeToNormalMaterial();
                    item.gameObject.layer = LayerMask.NameToLayer("Ground");
                }
                transparentItems.RemoveAt(i);
            }
        }
    }
}
