using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class BossDefeated : MonoBehaviour
    {
        [SerializeField] CallLevelDirectorStep step;


        public void BossDied()
        {
            step.CallStep();
        }

        public void ChangeScene(string sceneName)
        {
            if(NetworkManager.Singleton.IsServer)
            {
                NetworkManager.Singleton.SceneManager.LoadScene(sceneName, UnityEngine.SceneManagement.LoadSceneMode.Single);
            }
        }
    }
}
