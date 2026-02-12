using TW;
using Unity.Netcode;
using UnityEngine;

public class NetworkUtil : NetworkBehaviour
{
    public static NetworkUtil instance;

    private void Awake()
    {
        //if (NetworkUtil.instance != null) Destroy(gameObject);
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
    private void SetDialogueClientRpc(string dialogueData)
    {
        SetDialogue(dialogueData);
    }

    private void SetDialogue(string dialogueData)
    {
        if (DialogueMenu.instance != null)
            DialogueMenu.instance.SetDialogueList(Resources.Load<DialogueList>("Data/Dialogs/" + dialogueData));
    }

    [ServerRpc(RequireOwnership = false)]
    public void EnableDisableDialogueMenuServerRpc(bool enable)
    {
        DialogueMenu.instance.isEnabled.Value = enable;
        EnableDisableDialogueMenu(enable);
        EnableDisableDialogueMenuClientRpc(enable);
    }

    [ClientRpc(RequireOwnership = false)]
    private void EnableDisableDialogueMenuClientRpc(bool enable)
    {
        EnableDisableDialogueMenu(enable);
    }

    private void EnableDisableDialogueMenu(bool enable)
    {
        if (DialogueMenu.instance != null)
        {
        }
    }
}
