using System.Collections.Generic;
using Hallow.Combat;
using Hallow.Core;
using Unity.Netcode;
using UnityEngine;

namespace Hallow.Building
{
    /// <summary>A placed turret or barricade: has hit points, zombies may target it,
    /// and it falls apart (despawns) at zero.</summary>
    [RequireComponent(typeof(Health))]
    public class Structure : NetworkBehaviour
    {
        public static readonly List<Structure> Active = new();

        [SerializeField] BuildableDefinition def;

        public BuildableDefinition Def => def;
        public Health Health { get; private set; }

        void Awake()
        {
            Health = GetComponent<Health>();
        }

        public override void OnNetworkSpawn()
        {
            Active.Add(this);
            if (!IsServer) return;
            if (def != null) Health.SetMax(def.maxHp);
            Health.ServerDied += OnDied;
        }

        public override void OnNetworkDespawn()
        {
            Active.Remove(this);
            if (IsServer) Health.ServerDied -= OnDied;
        }

        void OnDied(ulong attacker)
        {
            FxManager.Instance?.Impact(transform.position + Vector3.up * 0.8f, Vector3.up, ImpactKind.Explosion);
            GameManager.Instance?.Announce($"{(def != null ? def.displayName : "Inshoot")} buzildi!");
            NetworkObject.Despawn(true);
        }
    }
}
