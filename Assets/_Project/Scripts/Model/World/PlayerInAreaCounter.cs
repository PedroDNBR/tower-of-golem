using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class PlayerInAreaCounter : MonoBehaviour
    {
        protected readonly List<PlayerController> playersInArea = new List<PlayerController>();

        protected void AddPlayerToArea(PlayerController player)
        {
            if (playersInArea.Contains(player)) return;

            playersInArea.Add(player);

            if (playersInArea.Count >= NetworkManager.Singleton.ConnectedClientsIds.Count)
                AllPlayersInArena();
        }

        protected void RemovePlayerFromArea(PlayerController player) => playersInArea.Remove(player);

        protected virtual void AllPlayersInArena() { }
    }
}
