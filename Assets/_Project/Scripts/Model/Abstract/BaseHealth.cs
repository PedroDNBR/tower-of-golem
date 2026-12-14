using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    public abstract class BaseHealth : NetworkBehaviour
    {
        public NetworkVariable<float> maxHealth = new NetworkVariable<float>(100f);
        public NetworkVariable<float> health = new NetworkVariable<float>(0);

        [SerializeField]
        protected Elements type;

        /// <summary>Current, max.</summary>
        public event Action<float, float> onHealthChanged;

        public event Action onDeath;

        public Elements Type { get => type; }
        public float Health { get => health.Value; }
        public float MaxHealth { get => maxHealth.Value; }

        /// <summary>Roots that already landed a hit this frame, so one swing cannot damage twice.</summary>
        protected readonly List<GameObject> objectsThatDamaged = new List<GameObject>();

        protected virtual void Start()
        {
            InitOnHealthChangedAction();
            if (IsServer) health.Value = maxHealth.Value;
        }

        public void InitOnHealthChangedAction()
        {
            health.OnValueChanged += (float old, float current) => onHealthChanged?.Invoke(current, maxHealth.Value);
        }

        /// <summary>Applies damage on the server. Returns the damage actually dealt.</summary>
        public virtual float TakeDamage(Elements damageType, float damage, GameObject origin)
        {
            if (!IsServer || origin == null) return 0f;

            GameObject originRoot = origin.transform.root.gameObject;
            if (objectsThatDamaged.Contains(originRoot)) return 0f;

            float totalDamage = damage * DamageMultiplier.Get(type, damageType);
            if (totalDamage <= 0) return 0f;

            objectsThatDamaged.Add(originRoot);

            health.Value -= totalDamage;
            if (health.Value <= 0) InvokeDead();

            return totalDamage;
        }

        private void LateUpdate()
        {
            if (!IsServer || objectsThatDamaged.Count == 0) return;
            objectsThatDamaged.Clear();
        }

        public void InvokeDead() => InvokeDeadServerRpc();

        [ServerRpc(RequireOwnership = false)]
        private void InvokeDeadServerRpc()
        {
            InvokeDeadClientRpc();
            InvokeDeadLocal();
        }

        [ClientRpc(RequireOwnership = false)]
        private void InvokeDeadClientRpc() => InvokeDeadLocal();

        public void InvokeDeadLocal()
        {
            onDeath?.Invoke();
            onDeath = null;
        }

        public void InvokeHealthUpdateCallback() => onHealthChanged?.Invoke(health.Value, maxHealth.Value);
    }
}
