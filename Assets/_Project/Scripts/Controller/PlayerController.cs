using System;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace TW
{
    public class PlayerController : MonoBehaviour
    {
        private PlayerMovement playerMovement;
        private PlayerCamera playerCamera;
        private PlayerSpell playerSpell;
        private PlayerHealth playerHealth;
        private PlayerUI playerUI;
        private PlayerDealDamageOnCollision playerDealDamage;

        [SerializeField]
        GameObject playerBody;

        public PlayerUI PlayerUI { get => playerUI; }
        public PlayerHealth PlayerHealth { get => playerHealth; }
        public PlayerMovement PlayerMovement { get => playerMovement; }
        public PlayerCamera PlayerCamera { get => playerCamera; }

        [Header("References")]
        public PlayerInput playerInput;

        private Vector2 movement;
        private Vector2 cachedMovement;
        private Vector3 cachedRigidbodyVelocity;

        private Vector2 analogicAim;
        private Vector2 mouseAim;
        private Vector2 lastMouseAim;

        public void OnEnable()
        {
            if (DialogueMenu.instance == null)
                SetupPlayerInputs();
            else
            {
                if (!DialogueMenu.instance.gameObject.activeSelf)
                    SetupPlayerInputs();
                DialogueMenu.instance.OnDialogStarted += DisableInput;
                DialogueMenu.instance.OnDialogStarted += InterruptMovement;
                DialogueMenu.instance.OnDialogEnded += SetupPlayerInputs;
                DialogueMenu.instance.OnDialogEnded += ContinueMovement;
            }
            Cursor.lockState = CursorLockMode.Confined;
        }

        private void SetupPlayerInputs()
        {
            if (playerInput == null)
            {
                playerInput = new PlayerInput();
                playerInput.Motion.Movement.performed += playerInput => movement = playerInput.ReadValue<Vector2>();
                playerInput.Motion.Jump.performed += playerInput => playerMovement.Jump();
                playerInput.Motion.Dash.performed += playerInput => playerMovement.Dash(movement.x, movement.y);
                playerInput.Actions.PrimarySpell.performed += playerInput => playerSpell.ShootInput();
                playerInput.Actions.SpecialSpell.performed += playerInput => playerSpell.ShootSpecialInput();
                playerInput.Settings.Menu.performed += playerInput => TogglePauseMenu();
                playerInput.Actions.AnalogicAim.performed += playerInput => analogicAim = playerInput.ReadValue<Vector2>();
                playerInput.Actions.MouseAim.performed += playerInput => mouseAim = playerInput.ReadValue<Vector2>();
            }
            playerInput.Enable();
        }

        private void TogglePauseMenu()
        {
            playerUI.TogglePauseMenu();
        }

        private void OnDisable()
        {
            InterruptMovement();

            DisableInput();
            if (DialogueMenu.instance != null)
            {
                DialogueMenu.instance.OnDialogStarted -= DisableInput;
                DialogueMenu.instance.OnDialogStarted -= InterruptMovement;
                DialogueMenu.instance.OnDialogEnded -= SetupPlayerInputs;
                DialogueMenu.instance.OnDialogEnded -= ContinueMovement;
            }
        }

        private void InterruptMovement()
        {
            cachedMovement = movement;
            movement = Vector2.zero;
            if (playerMovement.GetRigidbody() != null)
            {
                cachedRigidbodyVelocity = playerMovement.GetRigidbody().velocity;
                playerMovement.GetRigidbody().velocity = Vector3.zero;
            }
        }

        private void ContinueMovement()
        {
            movement = cachedMovement;
            cachedMovement = Vector2.zero;
            if (playerMovement.GetRigidbody() != null)
            {
                playerMovement.GetRigidbody().velocity = cachedRigidbodyVelocity;
                cachedRigidbodyVelocity = Vector3.zero;
            }
        }

        private void DisableInput()
        {
            if(playerInput != null) playerInput.Disable();
        }

        public void Awake()
        {
            playerMovement = GetComponent<PlayerMovement>();
            playerCamera = GetComponent<PlayerCamera>();
            playerSpell = GetComponent<PlayerSpell>();
            playerSpell.playerController = this;
            playerHealth = GetComponent<PlayerHealth>();
            playerHealth.playerController = this;
            playerUI = GetComponentInParent<PlayerUI>();
            playerUI.playerController = this;
            playerDealDamage = GetComponentInParent<PlayerDealDamageOnCollision>();
            playerDealDamage.playerController = this;
            playerSpell.PlayerCamera = playerCamera.PlayerCameraObj;
        }

        public void Start()
        {
            if (DialogueMenu.instance == null)
                    SetupPlayerInputs();
            else
            {
                if (!DialogueMenu.instance.gameObject.activeSelf)
                    SetupPlayerInputs();
                DialogueMenu.instance.OnDialogStarted += DisableInput;
                DialogueMenu.instance.OnDialogStarted += InterruptMovement;
                DialogueMenu.instance.OnDialogEnded += SetupPlayerInputs;
                DialogueMenu.instance.OnDialogEnded += ContinueMovement;
            }

            playerMovement.StaminaChanged += playerUI.StaminaTimeToSliderValue;
            playerHealth.onHealthChanged += playerUI.HealthValueToSliderValue;

            playerMovement.Init();

            playerDealDamage.Type = playerHealth.Type;
        }

        public void SetNetworkValues()
        {
            playerHealth = GetComponent<PlayerHealth>();
            playerHealth.playerController = this;
            playerDealDamage = GetComponentInParent<PlayerDealDamageOnCollision>();
            playerDealDamage.playerController = this;
            playerDealDamage.Type = playerHealth.Type;
        }

        private void Update()
        {
            if (playerInput == null) return;
            float delta = Time.deltaTime;
            playerMovement.Movement(movement.x, movement.y, delta);
        }

        private void FixedUpdate()
        {
            playerCamera.SetMaterialToTransparentWhenInFrontOfPlayer();
        }

        bool usingAnalogic = false;
        bool usingMouse = true;

        private void LateUpdate()
        {
            if (playerInput == null) return;
            float analogAmout = Mathf.Clamp01(Mathf.Abs(analogicAim.x) + Mathf.Abs(analogicAim.y));
            if(analogAmout > 0 && !usingAnalogic)
            {
                usingAnalogic = true;
                usingMouse = false;
            } else if (mouseAim != lastMouseAim)
            {
                usingAnalogic = false;
                usingMouse = true;
            }

            if (usingAnalogic)
                playerSpell.AimUsingAnalogic(analogicAim);

            if (usingMouse)
                playerSpell.AimToPosition();

            lastMouseAim = mouseAim;

            //playerCamera.MoveCamera(mouseAim);
        }

        public void Die()
        {
            DisableInput();
            DieServer();
        }

        public void DieServer()
        {
            if (playerDealDamage != null) playerDealDamage.enabled = false;
            if (playerMovement != null) playerMovement.enabled = false;
            if (playerSpell != null) playerSpell.enabled = false;
            if (playerHealth != null) playerHealth.enabled = false;
            if (playerUI != null) playerUI.enabled = false;
            if (playerBody != null) playerBody.SetActive(false);
            if (playerCamera != null) playerCamera.enabled = false;

            NetworkRigidbody netRb = GetComponent<NetworkRigidbody>();
            if (netRb != null) netRb.enabled = false;

            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.velocity = Vector3.zero;
                rb.isKinematic = true;
            }
            enabled = false;
        }
    }
}