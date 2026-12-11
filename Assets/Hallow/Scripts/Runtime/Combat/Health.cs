using System;
using Unity.Netcode;
using UnityEngine;

namespace Hallow.Combat
{
    public enum Team : byte { Defenders, Zombies }

    /// <summary>Networked hit points. Only the server changes them.</summary>
    public class Health : NetworkBehaviour
    {
        public const ulong NoAttacker = ulong.MaxValue;

        [SerializeField] float maxHp = 100f;
        [SerializeField] Team team = Team.Defenders;

        public readonly NetworkVariable<float> Hp = new(100f);
        readonly NetworkVariable<float> max = new(100f);

        /// <summary>Maximum hit points (synced: reinforcing the generator or a medkit raises it).</summary>
        public float MaxHp => IsSpawned ? max.Value : maxHp;
        public Team Team => team;
        public bool IsDead => Hp.Value <= 0f;
        public float Fraction => MaxHp > 0f ? Mathf.Clamp01(Hp.Value / MaxHp) : 0f;

        /// <summary>Server only: (amount, attacker client id or NoAttacker).</summary>
        public event Action<float, ulong> ServerDamaged;
        /// <summary>Server only: (attacker client id or NoAttacker).</summary>
        public event Action<ulong> ServerDied;
        /// <summary>Every peer: (old, new).</summary>
        public event Action<float, float> HpChanged;

        public void SetMax(float value, bool refill = true)
        {
            maxHp = Mathf.Max(1f, value);
            if (NetworkManager == null || !NetworkManager.IsServer) return;
            max.Value = maxHp;
            if (refill) Hp.Value = maxHp;
            else if (Hp.Value > maxHp) Hp.Value = maxHp;
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer)
            {
                max.Value = maxHp;
                Hp.Value = maxHp;
            }
            Hp.OnValueChanged += OnHp;
        }

        public override void OnNetworkDespawn()
        {
            Hp.OnValueChanged -= OnHp;
        }

        void OnHp(float oldValue, float newValue) => HpChanged?.Invoke(oldValue, newValue);

        /// <summary>Apply damage on the server. Returns true if it landed.</summary>
        public bool ServerDamage(float amount, ulong attacker = NoAttacker)
        {
            if (!IsServer || IsDead || amount <= 0f) return false;
            float hp = Mathf.Max(0f, Hp.Value - amount);
            Hp.Value = hp;
            ServerDamaged?.Invoke(amount, attacker);
            if (hp <= 0f) ServerDied?.Invoke(attacker);
            return true;
        }

        public void ServerRestore()
        {
            if (IsServer) Hp.Value = maxHp;
        }

        /// <summary>Server: add hit points up to the maximum (no effect on the dead).</summary>
        public void ServerHeal(float amount)
        {
            if (!IsServer || IsDead || amount <= 0f) return;
            Hp.Value = Mathf.Min(maxHp, Hp.Value + amount);
        }

        /// <summary>Find the Health that owns a collider (collider may sit on a child).</summary>
        public static Health Of(Component c) => c == null ? null : c.GetComponentInParent<Health>();
    }
}
