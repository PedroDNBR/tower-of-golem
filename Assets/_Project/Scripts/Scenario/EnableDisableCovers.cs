using Unity.Netcode;
using UnityEngine;

public class EnableDisableCovers : MonoBehaviour
{
    public bool mainEntranceCoverEnabled = true;
    public bool bossEntranceCoverEnabled = false;

    public GameObject mainEntranceCover;
    public GameObject bossEntranceCover;

    private void OnTriggerEnter(Collider other)
    {
        NetworkObject networkObject = other.GetComponentInParent<NetworkObject>();
        if(networkObject == null) networkObject = other.GetComponentInChildren<NetworkObject>();
        if (networkObject == null) networkObject = other.GetComponent<NetworkObject>();
        if (networkObject != null && !networkObject.IsLocalPlayer) return;
        mainEntranceCover.SetActive(mainEntranceCoverEnabled);
        bossEntranceCover.SetActive(bossEntranceCoverEnabled);
    }
}
