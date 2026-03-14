using System.Collections.Generic;
using UnityEngine;

namespace TW
{
    public class PlayerCamera : MonoBehaviour
    {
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

        private void Start()
        {
            if (cameraTransform == null && cameraPivot == null)
                return;

            cameraHolder.eulerAngles = cameraRotation;
            Vector3 newCameraPosition = new Vector3(transform.position.x, transform.position.y + cameraHeight, transform.position.z);
            cameraPivot.position = newCameraPosition;
            cameraHolder.position = new Vector3(cameraHolder.position.x, cameraHolder.position.y, cameraHolder.position.z + cameraDistance);
        }

        private bool locked = false;
        private float lastLockedX = 0;

        private void LateUpdate()
        {
            if (cameraTransform == null)
                return;

            //Vector3 newCameraPosition;
            //if (OverrideCameraPosition == Vector3.zero)
            //    newCameraPosition = new Vector3(transform.position.x, transform.position.y + cameraHeight, transform.position.z + cameraDistance);
            //else
            //    newCameraPosition = OverrideCameraPosition;

            Vector3 newCameraPosition = new Vector3(transform.position.x, transform.position.y + cameraHeight, transform.position.z);

            if(isRoundScenario)
            {
                 Vector3 direction = Vector3.zero - transform.position;

                cameraPivot.eulerAngles = new Vector3(
                    cameraPivot.eulerAngles.x, 
                    Quaternion.LookRotation(direction).eulerAngles.y, 
                    cameraPivot.eulerAngles.z
                );
            }

            cameraPivot.position = Vector3.Lerp(cameraPivot.position, newCameraPosition, Time.deltaTime * 10);

            if (LevelManager.instance != null)
            {
                Vector3 clampPosition = cameraHolder.position;
                clampPosition.x = Mathf.Clamp(clampPosition.x, LevelManager.instance.cameraClamp.x, LevelManager.instance.cameraClamp.y);
                clampPosition.y = Mathf.Clamp(clampPosition.y, 0.5f, 40);

                cameraHolder.position = clampPosition;
            }
        }

        //public void MoveCamera(Vector2 mousePosition)
        //{
        //    Vector3 newCameraPosition = new Vector3(transform.position.x, transform.position.y + cameraHeight, transform.position.z);
        //    cameraPivot.position = Vector3.Lerp(cameraPivot.position, newCameraPosition, Time.deltaTime * 10);
        //    Vector3 direction = Vector3.zero - transform.position;
        //    cameraPivot.eulerAngles = new Vector3(cameraPivot.eulerAngles.x, Quaternion.LookRotation(direction).eulerAngles.y, cameraPivot.eulerAngles.z);
        //    float screenWidth = Screen.width;
        //    float screenHeight = Screen.height;

        //    Vector2 center = new Vector2(screenWidth / 2f, screenHeight / 2f);
        //    Vector2 normalized = (mousePosition - center);
        //    normalized.x /= screenWidth / 2f;
        //    normalized.y /= screenHeight / 2f;

        //    float ellipseEquation = Mathf.Pow(normalized.x / radiusX, 2) + Mathf.Pow(normalized.y / radiusY, 2);
        //    bool wantsToMove = ellipseEquation > 1f;

        //    if (wantsToMove)
        //    {
        //        // Checa se o player está fora da zona segura (em world space)
        //        Vector3 cameraPos = cameraHolder.localPosition;

        //        Vector3 moveDirection = new Vector3(normalized.x, 0f, normalized.y).normalized;
        //        float t = Mathf.Clamp01((ellipseEquation - 1f) * 0.5f);
        //        float speed = Mathf.SmoothStep(0f, maxSpeed, t);
        //        Vector3 velocity = moveDirection * speed;
        //        Vector3 newPosition = cameraPos + velocity * Time.deltaTime;
        //        Vector3 lerpPosition = Vector3.Lerp(cameraPos, newPosition, Time.deltaTime * acceleration);
        //        lerpPosition.x = Mathf.Clamp(lerpPosition.x, cameraXPositionClamp.x, cameraXPositionClamp.y);
        //        lerpPosition.z = Mathf.Clamp(lerpPosition.z, cameraZPositionClamp.x, cameraZPositionClamp.y);
        //        cameraHolder.localPosition = lerpPosition;
        //        timer = maxTimer;
        //    }
        //    else
        //    {
        //        timer -= Time.deltaTime;

        //        if(timer <= 0)
        //        {
        //            Vector3 cameraPos = cameraHolder.localPosition;
        //            Vector3 lerpPosition = Vector3.Lerp(cameraPos, Vector3.zero, Time.deltaTime * acceleration * .004f);
        //            cameraHolder.localPosition = lerpPosition;
        //        }
        //    }
        //    if (LevelManager.instance != null)
        //    {
        //        Vector3 clampPosition = cameraHolder.position;
        //        clampPosition.x = Mathf.Clamp(clampPosition.x, LevelManager.instance.cameraClamp.x, LevelManager.instance.cameraClamp.y);
        //        clampPosition.y = Mathf.Clamp(clampPosition.y, 0.5f, 40);

        //        cameraHolder.position = clampPosition;
        //    }
        //}

        public void ResetCamera()
        {
            cameraHolder.localPosition = Vector3.zero;
        }


        private List<ChangeMaterialWhenObjectIsBehind> castedItems = new List<ChangeMaterialWhenObjectIsBehind>();
        
        public void SetMaterialToTransparentWhenInFrontOfPlayer()
        {
            Vector3 direction = (transform.position - playerCamera.transform.position).normalized;
            Ray ray = new Ray(playerCamera.transform.position, direction);
            RaycastHit hit;

            Debug.DrawRay(ray.origin, ray.direction * 999, Color.red);

            if (Physics.Raycast(ray, out hit, 999))
            {
                ChangeMaterialWhenObjectIsBehind changeMat = hit.collider.GetComponent<ChangeMaterialWhenObjectIsBehind>();
                if(changeMat != null)
                {
                    if (!castedItems.Contains(changeMat))
                    {
                        changeMat.ChangeToTransparentMaterial();
                        hit.transform.gameObject.layer = LayerMask.NameToLayer("Default");
                        castedItems.Add(changeMat);
                    }
                }
                else
                {
                    var cachedCastedItems = new List<ChangeMaterialWhenObjectIsBehind>(castedItems);
                    foreach (var item in cachedCastedItems)
                    {
                        item.ChangeToNormalMaterial();
                        item.gameObject.layer = LayerMask.NameToLayer("Ground");
                        castedItems.Remove(item);
                    }
                }
            }
        }
    }
}
