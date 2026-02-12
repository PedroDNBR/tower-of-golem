using System;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class FirstFloorController : NetworkBehaviour
    {
        [SerializeField] SpawnNetworkPlayers playerSpawner;

        [SerializeField] DialogueList greetingsDialogue;
        [SerializeField] DialogueList killedGuardsDialogue;
        [SerializeField] DialogueList killedCiviliansDialogue;

        [SerializeField] EnableBossfightOnDefeatingMinions enableBossfightOnDefeatingMinions;

        private void Awake()
        {
            if(NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
            {
                enableBossfightOnDefeatingMinions.onCitizenDefeated += CitizenDefeated;
                enableBossfightOnDefeatingMinions.onGuardsDefeated += GuardsDefeated;
            }
            if (playerSpawner != null)
                playerSpawner.OnSpawnedPlayers += Init;
        }

        private void Init()
        {
            if (!NetworkManager.Singleton.IsServer) return;

            BossArea.instance.onBossKilled += ChangeSceneToVictoryServerRpc;
            // NetworkUtil.instance.EnableDisableDialogueMenuServerRpc(false);
            NetworkUtil.instance.EnableDisableDialogueMenuServerRpc(true);
            NetworkUtil.instance.SetDialogueServerRpc(greetingsDialogue.name);
        }

        private void GuardsDefeated()
        {
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
            {
                enableBossfightOnDefeatingMinions.onCitizenDefeated -= CitizenDefeated;
                enableBossfightOnDefeatingMinions.onGuardsDefeated -= GuardsDefeated;
            }
            NetworkUtil.instance.SetDialogueServerRpc(killedGuardsDialogue.name);
            EnableBossfightServerRpc();
        }

        private void CitizenDefeated()
        {
            if (NetworkManager.Singleton.IsServer)
            {
                enableBossfightOnDefeatingMinions.onCitizenDefeated -= CitizenDefeated;
                enableBossfightOnDefeatingMinions.onGuardsDefeated -= GuardsDefeated;
            }
            NetworkUtil.instance.SetDialogueServerRpc(killedCiviliansDialogue.name);
            EnableBossfightServerRpc();
        }

        [ServerRpc(RequireOwnership = false)]
        private void EnableBossfightServerRpc()
        {
            EnableBossfight();
            EnableBossfightClientRpc();
        }

        [ClientRpc(RequireOwnership = false)]
        private void EnableBossfightClientRpc()
        {
            EnableBossfight();
        }

        private async void EnableBossfight()
        {
            BossArea.instance.gameObject.SetActive(true);
            //LevelManager.instance.bossArenaLeftDoor.SetActive(false);
            //LevelManager.instance.bossArenaRightDoor.SetActive(false);
            await LevelManager.instance.OpenDoorsLerp(1f);
        }

        [ServerRpc(RequireOwnership = false)]
        private void ChangeSceneToVictoryServerRpc()
        {
            NetworkManager.Singleton.SceneManager.LoadScene("YouWin", UnityEngine.SceneManagement.LoadSceneMode.Single);
        }
    }
}
