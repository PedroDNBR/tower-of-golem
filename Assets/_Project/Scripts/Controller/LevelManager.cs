using System.Threading.Tasks;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class LevelManager : NetworkBehaviour
    {
        public static LevelManager instance;

        public LevelManager() { instance = this; }

        public GameObject bossArenaLeftDoor;
        public GameObject bossArenaRightDoor;

        [Header("Left Door")]
        public float leftDoorClosedRotation = 180;
        public float leftDoorOpenRotation = -60;

        [Header("Right Door")]
        public float doorClosedRotation = 180;
        public float doorOpenRotation = -300;

        public MeshRenderer scenarioLimit;
        public Vector2 cameraClamp;

        private void Start()
        {
            if (IsServer) BossArea.instance.onBossSpawned += () => CloseDoorsOnBossFightStartServerRpc(.5f);
        }

        public Task OpenDoorsLerp(float lerpTime) =>
            LerpDoors(
                new Vector3(-90, 0, leftDoorOpenRotation),
                new Vector3(-90, 0, doorOpenRotation),
                lerpTime);

        public Task CloseDoorsLerp(float lerpTime)
        {
            BossArea.instance.transform.localScale = BossArea.instance.startScale;

            return LerpDoors(
                new Vector3(-90, 0, leftDoorClosedRotation),
                new Vector3(-90, 0, doorClosedRotation),
                lerpTime);
        }

        private async Task LerpDoors(Vector3 leftRotation, Vector3 rightRotation, float lerpTime)
        {
            Quaternion leftStart = bossArenaLeftDoor.transform.rotation;
            Quaternion rightStart = bossArenaRightDoor.transform.rotation;
            Quaternion leftEnd = Quaternion.Euler(leftRotation);
            Quaternion rightEnd = Quaternion.Euler(rightRotation);

            float currentLerpTime = 0f;
            while (currentLerpTime < lerpTime)
            {
                float t = currentLerpTime / lerpTime;
                bossArenaLeftDoor.transform.rotation = Quaternion.Lerp(leftStart, leftEnd, t);
                bossArenaRightDoor.transform.rotation = Quaternion.Lerp(rightStart, rightEnd, t);

                currentLerpTime += Time.deltaTime;
                await Task.Yield();
            }

            bossArenaLeftDoor.transform.rotation = leftEnd;
            bossArenaRightDoor.transform.rotation = rightEnd;
        }

        [ServerRpc]
        private void CloseDoorsOnBossFightStartServerRpc(float lerpTime)
        {
            CloseDoorsOnBossFightStartClientRpc(lerpTime);
            _ = CloseDoorsLerp(lerpTime);
        }

        [ClientRpc]
        private void CloseDoorsOnBossFightStartClientRpc(float lerpTime) => _ = CloseDoorsLerp(lerpTime);
    }
}
