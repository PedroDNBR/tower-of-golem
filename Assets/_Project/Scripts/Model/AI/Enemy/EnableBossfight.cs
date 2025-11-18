using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class EnableBossfight : MonoBehaviour
    {
        public static EnableBossfight instance;

        private void Awake()
        {
            instance = this;
        }


        public void EnableFight()
        {
            EnableBossfightServerRpc();
        }

        [ServerRpc(RequireOwnership = false)]
        private void EnableBossfightServerRpc()
        {
            EnableBossFight();
            EnableBossfightClientRpc();
        }

        [ClientRpc(RequireOwnership = false)]
        private void EnableBossfightClientRpc()
        {
            EnableBossFight();
        }

        private async void EnableBossFight()
        {
            BossArea.instance.gameObject.SetActive(true);
            //LevelManager.instance.bossArenaLeftDoor.SetActive(false);
            //LevelManager.instance.bossArenaRightDoor.SetActive(false);
            await LevelManager.instance.OpenDoorsLerp(1f);
        }
    }
}