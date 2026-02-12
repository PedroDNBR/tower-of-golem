using System;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class FirstFloorController : NetworkBehaviour
    {
        DialogueList[] dialogues = new DialogueList[3];

        [SerializeField] DialogueList greetingsDialogue;
        [SerializeField] DialogueList killedGuardsDialogue;
        [SerializeField] DialogueList killedCiviliansDialogue;

        [SerializeField] EnableBossfightOnDefeatingMinions enableBossfightOnDefeatingMinions;

        private void Awake()
        {
            dialogues[0] = greetingsDialogue;
            dialogues[1] = killedGuardsDialogue;
            dialogues[2] = killedCiviliansDialogue;

            if(NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
            {
                enableBossfightOnDefeatingMinions.onCitizenDefeated += CitizenDefeated;
                enableBossfightOnDefeatingMinions.onGuardsDefeated += GuardsDefeated;
            }
        }

        private void Start()
        {
            BossArea.instance.onBossKilled += ChangeSceneToVictoryServerRpc;
        }

        private void GuardsDefeated()
        {
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
            {
                enableBossfightOnDefeatingMinions.onCitizenDefeated -= CitizenDefeated;
                enableBossfightOnDefeatingMinions.onGuardsDefeated -= GuardsDefeated;
            }
            SetDialogueServerRpc(1);
            EnableBossfightServerRpc();
        }

        private void CitizenDefeated()
        {
            if (NetworkManager.Singleton.IsServer)
            {
                enableBossfightOnDefeatingMinions.onCitizenDefeated -= CitizenDefeated;
                enableBossfightOnDefeatingMinions.onGuardsDefeated -= GuardsDefeated;
            }
            SetDialogueServerRpc(2);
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
        private void SetDialogueServerRpc(int dialogueIndex)
        {
            SetDialogue(dialogueIndex);
            SetDialogueClientRpc(dialogueIndex);
        }

        [ClientRpc(RequireOwnership = false)]
        private void SetDialogueClientRpc(int dialogueIndex)
        {
            SetDialogue(dialogueIndex);
        }

        private void SetDialogue(int dialogueIndex)
        {
            DialogueMenu.instance.SetDialogueList(dialogues[dialogueIndex]);
        }

        [ServerRpc(RequireOwnership = false)]
        private void ChangeSceneToVictoryServerRpc()
        {
            NetworkManager.Singleton.SceneManager.LoadScene("YouWin", UnityEngine.SceneManagement.LoadSceneMode.Single);
        }
    }
}
