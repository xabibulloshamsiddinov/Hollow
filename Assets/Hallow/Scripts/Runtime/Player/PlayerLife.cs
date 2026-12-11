using System.Collections.Generic;
using Hallow.Combat;
using Hallow.Core;
using Unity.Netcode;
using UnityEngine;

namespace Hallow.Player
{
    /// <summary>Player death and respawn (server decides, owner is teleported).
    /// The same component sits on the AI teammate (PlayerBot prefab, <see cref="IsBot"/>).</summary>
    [RequireComponent(typeof(Health), typeof(PlayerController))]
    public class PlayerLife : NetworkBehaviour
    {
        public static readonly List<PlayerLife> All = new();

        /// <summary>Attacker id the AI teammate uses for damage (it has no client of its own).</summary>
        public const ulong BotAttackerId = ulong.MaxValue - 1;

        [Tooltip("AI teammate (server-controlled), not a human player.")]
        [SerializeField] bool bot;

        public readonly NetworkVariable<bool> Dead = new(false);
        public readonly NetworkVariable<double> RespawnAt = new(0);

        PlayerController pc;

        public Health Health { get; private set; }
        public bool IsAlive => !Dead.Value && Health != null && !Health.IsDead;
        public bool IsBot => bot;
        public bool IsHostPlayer => !bot && OwnerClientId == NetworkManager.ServerClientId;
        public string DisplayName => bot ? "Sherik (bot)" : IsHostPlayer ? "1-o'yinchi" : "2-o'yinchi";
        /// <summary>Id this player's damage is reported with (zombies hold a grudge against it).</summary>
        public ulong AttackerId => bot ? BotAttackerId : OwnerClientId;

        /// <summary>Human players only (the bot teammate is not counted).</summary>
        public static int HumanCount
        {
            get
            {
                int n = 0;
                foreach (var p in All)
                    if (p != null && !p.bot) n++;
                return n;
            }
        }

        public float RespawnRemaining =>
            NetworkManager == null ? 0f : Mathf.Max(0f, (float)(RespawnAt.Value - NetworkManager.ServerTime.Time));

        void Awake()
        {
            Health = GetComponent<Health>();
            pc = GetComponent<PlayerController>();
        }

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            if (!IsServer) return;
            var gm = GameManager.Instance;
            if (gm != null && gm.Config != null) Health.SetMax(gm.Config.playerMaxHp);
            Health.ServerDied += OnDied;
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            if (IsServer) Health.ServerDied -= OnDied;
        }

        void OnDied(ulong attacker)
        {
            var gm = GameManager.Instance;
            float wait = gm != null && gm.Config != null ? gm.Config.respawnSeconds : 10f;
            Dead.Value = true;
            RespawnAt.Value = NetworkManager.ServerTime.Time + wait;
            gm?.Announce($"{DisplayName} yiqildi! {wait:0} soniyadan keyin qaytadi.");
        }

        void Update()
        {
            if (!IsServer || !Dead.Value) return;
            var gm = GameManager.Instance;
            if (gm != null && (gm.State.Value == GameState.Defeat || gm.State.Value == GameState.Victory)) return;
            if (NetworkManager.ServerTime.Time < RespawnAt.Value) return;
            Health.ServerRestore();
            Dead.Value = false;
            if (gm != null)
            {
                var sp = gm.SpawnPointFor(this);
                pc.TeleportRpc(sp.position, sp.eulerAngles.y);
            }
        }
    }
}
