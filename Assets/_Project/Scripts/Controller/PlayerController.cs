using Unity.Netcode.Components;
using UnityEngine;

namespace TW
{
    public class PlayerController : MonoBehaviour
    {
        [SerializeField]
        GameObject playerBody;

        [Header("References")]
        public PlayerInput playerInput;

        private PlayerMovement playerMovement;
        private PlayerCamera playerCamera;
        private PlayerSpell playerSpell;
        private PlayerHealth playerHealth;
        private PlayerUI playerUI;
        private PlayerDealDamageOnCollision playerDealDamage;

        public PlayerUI PlayerUI { get => playerUI; }
        public PlayerHealth PlayerHealth { get => playerHealth; }
        public PlayerMovement PlayerMovement { get => playerMovement; }
        public PlayerCamera PlayerCamera { get => playerCamera; }

        private Vector2 movement;
        private Vector2 cachedMovement;
        private Vector3 cachedRigidbodyVelocity;

        private Vector2 analogicAim;
        private Vector2 mouseAim;
        private Vector2 lastMouseAim;

        private bool usingAnalogic = false;
        private bool subscribedToDialogue = false;

        public void Awake()
        {
            playerMovement = GetComponent<PlayerMovement>();
            playerCamera = GetComponent<PlayerCamera>();
            playerSpell = GetComponent<PlayerSpell>();
            playerUI = GetComponentInParent<PlayerUI>();

            playerSpell.playerController = this;
            playerUI.playerController = this;
            playerSpell.PlayerCamera = playerCamera.PlayerCameraObj;

            SetNetworkValues();
        }

        public void OnEnable()
        {
            BindDialogue();
            Cursor.lockState = CursorLockMode.Confined;
        }

        public void Start()
        {
            BindDialogue();

            playerMovement.StaminaChanged += playerUI.StaminaTimeToSliderValue;
            playerHealth.onHealthChanged += playerUI.HealthValueToSliderValue;

            playerMovement.Init();
        }

        private void OnDisable()
        {
            InterruptMovement();
            DisableInput();
            UnbindDialogue();
        }

        /// <summary>Enabling and starting both need this, but the handlers must only be attached once.</summary>
        private void BindDialogue()
        {
            if (DialogueMenu.instance == null)
            {
                SetupPlayerInputs();
                return;
            }

            if (!DialogueMenu.instance.gameObject.activeSelf)
                SetupPlayerInputs();

            if (subscribedToDialogue) return;
            subscribedToDialogue = true;

            DialogueMenu.instance.OnDialogStarted += DisableInput;
            DialogueMenu.instance.OnDialogStarted += InterruptMovement;
            DialogueMenu.instance.OnDialogEnded += SetupPlayerInputs;
            DialogueMenu.instance.OnDialogEnded += ContinueMovement;
        }

        private void UnbindDialogue()
        {
            if (!subscribedToDialogue || DialogueMenu.instance == null) return;
            subscribedToDialogue = false;

            DialogueMenu.instance.OnDialogStarted -= DisableInput;
            DialogueMenu.instance.OnDialogStarted -= InterruptMovement;
            DialogueMenu.instance.OnDialogEnded -= SetupPlayerInputs;
            DialogueMenu.instance.OnDialogEnded -= ContinueMovement;
        }

        private void SetupPlayerInputs()
        {
            if (playerInput == null)
            {
                playerInput = new PlayerInput();
                playerInput.Motion.Movement.performed += ctx => movement = ctx.ReadValue<Vector2>();
                playerInput.Motion.Jump.performed += _ => playerMovement.Jump();
                playerInput.Motion.Dash.performed += _ => playerMovement.Dash(movement.x, movement.y);
                playerInput.Actions.PrimarySpell.performed += _ => playerSpell.ShootInput();
                playerInput.Actions.SpecialSpell.performed += _ => playerSpell.ShootSpecialInput();
                playerInput.Settings.Menu.performed += _ => playerUI.TogglePauseMenu();
                playerInput.Actions.AnalogicAim.performed += ctx => analogicAim = ctx.ReadValue<Vector2>();
                playerInput.Actions.MouseAim.performed += ctx => mouseAim = ctx.ReadValue<Vector2>();
            }
            playerInput.Enable();
        }

        private void DisableInput() => playerInput?.Disable();

        private void InterruptMovement()
        {
            cachedMovement = movement;
            movement = Vector2.zero;

            Rigidbody rigid = playerMovement.GetRigidbody();
            if (rigid == null) return;

            cachedRigidbodyVelocity = rigid.linearVelocity;
            rigid.linearVelocity = Vector3.zero;
        }

        private void ContinueMovement()
        {
            movement = cachedMovement;
            cachedMovement = Vector2.zero;

            Rigidbody rigid = playerMovement.GetRigidbody();
            if (rigid == null) return;

            rigid.linearVelocity = cachedRigidbodyVelocity;
            cachedRigidbodyVelocity = Vector3.zero;
        }

        /// <summary>Re-resolves the components that the network spawn path replaces.</summary>
        public void SetNetworkValues()
        {
            playerHealth = GetComponent<PlayerHealth>();
            playerDealDamage = GetComponentInParent<PlayerDealDamageOnCollision>();

            playerHealth.playerController = this;
            playerDealDamage.playerController = this;
            playerDealDamage.Type = playerHealth.Type;
        }

        private void Update()
        {
            if (playerInput == null) return;
            playerMovement.Movement(movement.x, movement.y, Time.deltaTime);
        }

        private void FixedUpdate() => playerCamera.SetMaterialToTransparentWhenInFrontOfPlayer();

        private void LateUpdate()
        {
            if (playerInput == null) return;

            UpdateAimDevice();

            if (usingAnalogic)
                playerSpell.AimUsingAnalogic(analogicAim);
            else
                playerSpell.AimToPosition();

            lastMouseAim = mouseAim;
        }

        /// <summary>Last device to move wins, so the crosshair does not fight between stick and mouse.</summary>
        private void UpdateAimDevice()
        {
            bool analogMoved = Mathf.Abs(analogicAim.x) + Mathf.Abs(analogicAim.y) > 0;

            if (analogMoved) usingAnalogic = true;
            else if (mouseAim != lastMouseAim) usingAnalogic = false;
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
            if (playerCamera != null) playerCamera.enabled = false;
            if (playerBody != null) playerBody.SetActive(false);

            NetworkRigidbody netRb = GetComponent<NetworkRigidbody>();
            if (netRb != null) netRb.enabled = false;

            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.isKinematic = true;
            }

            enabled = false;
        }
    }
}
