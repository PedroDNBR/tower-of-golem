using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public class SpectatorController : NetworkBehaviour
    {
        private const ulong NoPlayerSpectated = 99999;

        [Header("References")]
        public PlayerInput playerInput;

        private readonly NetworkVariable<ulong> currentPlayerSpectedId = new NetworkVariable<ulong>(NoPlayerSpectated);

        private PlayerCamera spectatorCamera;
        private BaseUI spectatorUI;

        private Transform playerToSpectateTransform;
        private BaseHealth spectatedHealth;

        public void Awake()
        {
            spectatorCamera = GetComponent<PlayerCamera>();
            spectatorUI = GetComponentInParent<BaseUI>();
        }

        private void OnEnable()
        {
            if (DialogueMenu.instance != null)
            {
                DialogueMenu.instance.OnDialogStarted += DisableInput;
                DialogueMenu.instance.OnDialogEnded += SetupPlayerInputs;
            }

            SetupPlayerInputs();
        }

        private void OnDisable()
        {
            DisableInput();

            if (DialogueMenu.instance != null)
            {
                DialogueMenu.instance.OnDialogStarted -= DisableInput;
                DialogueMenu.instance.OnDialogEnded -= SetupPlayerInputs;
            }
        }

        public void Start()
        {
            currentPlayerSpectedId.OnValueChanged += (ulong previous, ulong current) => FollowPlayer(current);
            RequestInitialSpectateServerRpc();
        }

        private void FollowPlayer(ulong clientId)
        {
            PlayerController target = FindObjectsOfType<PlayerController>()
                .FirstOrDefault(p =>
                {
                    NetworkObject netObj = p.GetComponentInParent<NetworkObject>();
                    return netObj != null && netObj.OwnerClientId == clientId;
                });

            if (target == null) return;

            if (spectatedHealth != null) spectatedHealth.onDeath -= OnPlayerDies;

            playerToSpectateTransform = target.transform;
            spectatedHealth = target.GetComponent<BaseHealth>();
            if (spectatedHealth != null) spectatedHealth.onDeath += OnPlayerDies;
        }

        private void OnPlayerDies() => RequestInitialSpectateServerRpc();

        [ServerRpc(RequireOwnership = false)]
        private void RequestInitialSpectateServerRpc() => SpectatePlayerByOffset(+1);

        private void SetupPlayerInputs()
        {
            if (playerInput == null)
            {
                playerInput = new PlayerInput();
                playerInput.Actions.PrimarySpell.performed += _ => SpectatePlayerByOffsetServerRpc(+1);
                playerInput.Actions.SpecialSpell.performed += _ => SpectatePlayerByOffsetServerRpc(-1);
                playerInput.Settings.Menu.performed += _ => TogglePauseMenu();
            }
            playerInput.Enable();
        }

        [ServerRpc]
        private void SpectatePlayerByOffsetServerRpc(int offset) => SpectatePlayerByOffset(offset);

        private void SpectatePlayerByOffset(int offset)
        {
            List<ulong> aliveKeys = ((NetworkGameManager)NetworkManager.Singleton).players
                .Where(IsAlive)
                .Select(p => p.Key)
                .OrderBy(k => k)
                .ToList();

            if (aliveKeys.Count == 0) return;

            int currentIndex = aliveKeys.IndexOf(currentPlayerSpectedId.Value);
            if (currentIndex == -1)
            {
                currentPlayerSpectedId.Value = aliveKeys[0];
                return;
            }

            int nextIndex = (currentIndex + offset + aliveKeys.Count) % aliveKeys.Count;
            currentPlayerSpectedId.Value = aliveKeys[nextIndex];
        }

        private static bool IsAlive(KeyValuePair<ulong, NetworkObject> player)
        {
            if (player.Value == null) return false;
            if (player.Value.GetComponentInChildren<PlayerController>() == null) return false;

            BaseHealth health = player.Value.GetComponentInChildren<BaseHealth>();
            return health != null && health.Health > 0;
        }

        private void TogglePauseMenu()
        {
            if (spectatorUI != null) spectatorUI.TogglePauseMenu();
        }

        private void DisableInput() => playerInput?.Disable();

        private void LateUpdate()
        {
            if (playerToSpectateTransform == null) return;
            transform.position = playerToSpectateTransform.position;
        }

        public void Die()
        {
            DisableInput();
            Destroy(spectatorCamera);
            Destroy(this);
        }
    }
}
