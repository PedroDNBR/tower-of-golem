using System.Collections.Generic;
using UnityEngine;

namespace TW
{
    public class ShakeCameraManager : MonoBehaviour
    {
        [SerializeField]
        public List<CameraShakeInfo> cameraShakeInfos = new List<CameraShakeInfo>();

        /// <summary>Animation event; the argument indexes <see cref="cameraShakeInfos"/>.</summary>
        public void ShakeCamera(int i)
        {
            if (CameraShake.Instance == null || i < 0 || i >= cameraShakeInfos.Count) return;

            CameraShakeInfo info = cameraShakeInfos[i];
            CameraShake.Instance.ShakeCamera(info.strength, info.shakeTime, info.shakeVelocity);
        }
    }
}
