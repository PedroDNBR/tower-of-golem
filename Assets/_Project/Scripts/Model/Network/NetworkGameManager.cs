using UnityEngine;
using Unity.Netcode;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.SceneManagement;

namespace TW
{
    public class NetworkGameManager : NetworkManager
    {
        private const float AllPlayersDiedCheckDelay = 1f;
        private const float RestartDelay = 2f;

        [SerializeField]
        public GameObject newPlayerPrefab;

        [SerializeField]
        public GameObject spectatorPrefab;

        [SerializeField]
        public GameObject dialogue;

        public Dictionary<ulong, NetworkObject> players = new();
        public Dictionary<ulong, NetworkObject> spectators = new();
        public Dictionary<ulong, NetworkObject> mobs = new();

        public DialogueMenu DialogMenu;

        private void Start()
        {
            UnityEngine.SceneManagement.SceneManager.activeSceneChanged += (Scene from, Scene to) => ClearVariables();
        }

        public void SpawnPlayers(Transform[] spawnPoints = null)
        {
            if (!IsServer) return;

            GameObject dialogueObj = Instantiate(dialogue);
            dialogueObj.GetComponent<NetworkObject>().Spawn(true);
            DialogMenu = dialogueObj.GetComponent<DialogueMenu>();

            bool hasSpawnPoints = spawnPoints != null && spawnPoints.Length > 0;
            int i = 0;

            foreach (ulong client in ConnectedClientsIds)
            {
                Vector3 position = Vector3.zero;
                Quaternion rotation = Quaternion.identity;

                if (hasSpawnPoints)
                {
                    // Wrap around so more players than spawn points still spawn somewhere valid.
                    Transform spawnPoint = spawnPoints[i % spawnPoints.Length];
                    position = spawnPoint.position;
                    rotation = spawnPoint.rotation;
                    i++;
                }

                GameObject newPlayer = Instantiate(newPlayerPrefab, position, rotation);
                NetworkObject networkObject = newPlayer.GetComponent<NetworkObject>();
                networkObject.SpawnAsPlayerObject(client, true);
                players.Add(client, networkObject);

                if (ConnectedClients.Count > 1)
                {
                    networkObject.GetComponentInChildren<BaseHealth>().onDeath +=
                        () => Invoke(nameof(CheckAllPlayersDied), AllPlayersDiedCheckDelay);
                }
            }
        }

        public void DespawnPlayer(NetworkObject player)
        {
            players.Remove(player.OwnerClientId);
            player.Despawn();
        }

        public void SpawnSpectator(ulong client)
        {
            GameObject newSpectator = Instantiate(spectatorPrefab);
            NetworkObject networkObject = newSpectator.GetComponent<NetworkObject>();
            networkObject.SpawnAsPlayerObject(client, true);
            spectators.Add(client, networkObject);
        }

        public void DespawnSpectator(NetworkObject spectator)
        {
            spectators.Remove(spectator.OwnerClientId);
            spectator.Despawn();
        }

        public GameObject SpawnMob(GameObject mob, Transform spawnPoint)
        {
            if (!IsServer) return null;

            GameObject newMob = Instantiate(mob, spawnPoint.position, spawnPoint.rotation);
            NetworkObject networkObject = newMob.GetComponent<NetworkObject>();
            networkObject.Spawn(true);
            mobs.Add(networkObject.NetworkObjectId, networkObject);

            newMob.GetComponent<EnemyHealth>().onDeath += () => DespawnMob(networkObject, true);

            return newMob;
        }

        public void DespawnMob(NetworkObject network, bool destroy)
        {
            if (!IsServer) return;
            network.Despawn(destroy);
        }

        private void ClearVariables()
        {
            DespawnAll(players);
            DespawnAll(spectators);
            DespawnAll(mobs);
        }

        private static void DespawnAll(Dictionary<ulong, NetworkObject> tracked)
        {
            foreach (NetworkObject networkObject in tracked.Values)
            {
                if (networkObject == null) continue;

                networkObject.Despawn();
                if (networkObject != null) Destroy(networkObject.gameObject);
            }

            tracked.Clear();
        }

        private void CheckAllPlayersDied()
        {
            if (!IsServer) return;

            bool anyAlive = players.Values.Any(IsAlive);
            if (!anyAlive) Invoke(nameof(RestartScene), RestartDelay);
        }

        private static bool IsAlive(NetworkObject player)
        {
            if (player == null || player.IsLocalPlayer) return false;

            PlayerHealth health = player.GetComponentInChildren<PlayerHealth>();
            return health == null || health.Health > 0;
        }

        private void RestartScene() =>
            SceneManager.LoadScene(
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, LoadSceneMode.Single);
    }
}
