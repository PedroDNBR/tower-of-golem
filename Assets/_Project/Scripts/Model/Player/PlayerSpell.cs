using UnityEngine;
using UnityEngine.InputSystem;
using System.Collections.Generic;
using Unity.Netcode;

namespace TW
{
    public class PlayerSpell : NetworkBehaviour
    {
        private const float SpecialInputCooldown = 0.5f;
        private const float SpellcasterHeightOffset = 1.6f;
        private const float SpellcasterFollowLerp = .1f;
        private const float AimRayDistance = 1000f;

        [SerializeField]
        private Transform spellcasterPivot;
        [SerializeField]
        private Transform spellcaster;
        [SerializeField]
        private LayerMask layer;

        [SerializeField]
        List<Spell> spells = new List<Spell>();

        [SerializeField]
        List<Spell> specialSpells = new List<Spell>();

        [SerializeField]
        NetworkVariable<int> equippedSpell = new NetworkVariable<int>(0);

        [SerializeField]
        private NetworkVariable<float> attackDelay = new NetworkVariable<float>(1.5f);

        [SerializeField]
        private NetworkVariable<float> lastShot = new NetworkVariable<float>(0);

        private readonly Dictionary<Spell, bool> specialSpellsUsageList = new Dictionary<Spell, bool>();

        private Camera playerCamera;

        private bool canUseSpecial = true;

        [HideInInspector]
        public PlayerController playerController;

        public Camera PlayerCamera { get => playerCamera; set => playerCamera = value; }

        /// <summary>Netcode already keeps this in sync, so the cooldown needs no RPCs of its own.</summary>
        private float ServerNow => NetworkManager.ServerTime.TimeAsFloat;

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            for (int i = 0; i < specialSpells.Count; i++)
                specialSpellsUsageList[specialSpells[i]] = false;

            if (IsServer) lastShot.Value = ServerNow;
        }

        public void AimToPosition()
        {
            Ray ray = playerCamera.ScreenPointToRay(Mouse.current.position.ReadValue());

            if (Physics.Raycast(ray, out RaycastHit hit, AimRayDistance, layer))
                spellcaster.LookAt(hit.point);
        }

        public void AimUsingAnalogic(Vector3 aim)
        {
            if (aim.x == 0 && aim.y == 0) return;
            spellcaster.rotation = Quaternion.LookRotation(new Vector3(aim.x, 0, aim.y));
        }

        public void ShootInput()
        {
            if (ServerNow <= attackDelay.Value + lastShot.Value) return;

            // The local cast is cosmetic; the server casts the one that deals damage.
            Shoot();

            if (IsServer)
            {
                lastShot.Value = ServerNow;
                ShootClientRpc();
            }
            else
            {
                ShootServerRpc();
            }
        }

        public void Shoot() => InstantiateSpell(spells[equippedSpell.Value]);

        [ServerRpc]
        public void ShootServerRpc()
        {
            Shoot();
            lastShot.Value = ServerNow;
            ShootClientRpc();
        }

        [ClientRpc]
        public void ShootClientRpc()
        {
            if (IsServer || IsLocalPlayer) return;
            Shoot();
        }

        public void ShootSpecialInput()
        {
            if (!canUseSpecial) return;

            ShootSpecial();

            if (IsServer) ShootSpecialClientRpc();
            else ShootSpecialServerRpc();

            canUseSpecial = false;
            Invoke(nameof(ResetCanUseSpecial), SpecialInputCooldown);
        }

        private void ResetCanUseSpecial() => canUseSpecial = true;

        public void ShootSpecial()
        {
            Spell special = specialSpells[equippedSpell.Value];
            if (specialSpellsUsageList[special]) return;

            specialSpellsUsageList[special] = true;
            InstantiateSpell(special);
        }

        [ServerRpc]
        public void ShootSpecialServerRpc()
        {
            ShootSpecial();
            ShootSpecialClientRpc();
        }

        [ClientRpc]
        public void ShootSpecialClientRpc()
        {
            if (IsServer || IsLocalPlayer) return;
            ShootSpecial();
        }

        public void InstantiateSpell(Spell spell)
        {
            PoolObject spellCasted = ObjectPoolController.instance.InstantiateSpell(
                spell.spellId,
                spellcaster.position,
                spellcaster.rotation
            );

            Projectile projectile = spellCasted.GetComponent<Projectile>();
            if (projectile != null)
            {
                projectile.Speed = spell.speed;
                projectile.Gravity = spell.gravity;
            }

            var onEnter = ComponentUtils.FindInHierarchy<DealDamageWhenTriggerEnter>(spellCasted);
            if (onEnter != null) onEnter.playerController = playerController;

            var onStay = ComponentUtils.FindInHierarchy<DealDamageWhenTriggerStay>(spellCasted);
            if (onStay != null) onStay.playerController = playerController;
        }

        private void Update()
        {
            Vector3 followPosition = transform.position;
            followPosition.y += SpellcasterHeightOffset;

            spellcasterPivot.position = Vector3.Lerp(spellcasterPivot.position, followPosition, SpellcasterFollowLerp);
        }
    }
}
