using Unity.Netcode;
using UnityEngine;

namespace TW
{
    /// <summary>Relays dialogue state from the server to every client.</summary>
    public class NetworkUtil : NetworkBehaviour
    {
        private const string DialoguePath = "Data/Dialogs/";

        public static NetworkUtil instance;

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            instance = this;
        }

        [ServerRpc(RequireOwnership = false)]
        public void SetDialogueServerRpc(string dialogueData)
        {
            SetDialogue(dialogueData);
            SetDialogueClientRpc(dialogueData);
        }

        [ClientRpc(RequireOwnership = false)]
        private void SetDialogueClientRpc(string dialogueData) => SetDialogue(dialogueData);

        private void SetDialogue(string dialogueData)
        {
            if (DialogueMenu.instance == null) return;

            var dialogueList = Resources.Load<DialogueList>(DialoguePath + dialogueData);
            if (dialogueList == null)
            {
                Debug.LogWarning($"Dialogue list not found: {DialoguePath}{dialogueData}");
                return;
            }

            DialogueMenu.instance.SetDialogueList(dialogueList);
        }

        [ServerRpc(RequireOwnership = false)]
        public void EnableDisableDialogueMenuServerRpc(bool enable)
        {
            if (DialogueMenu.instance == null) return;

            // The NetworkVariable change is what actually shows/hides the menu on every client.
            DialogueMenu.instance.isEnabled.Value = enable;
        }
    }
}
