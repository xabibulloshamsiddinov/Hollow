using Hallow.Player;
using Unity.Netcode;
using UnityEngine;

namespace Hallow.Building
{
    /// <summary>A turret platform on a balcony or the roof. E buys a machine-gun turret here; after that
    /// the turret itself is the interactable (upgrades and repairs). If the turret is destroyed the
    /// platform is free again.</summary>
    public class TurretMount : Interactable
    {
        [SerializeField] BuildableDefinition turret;
        [SerializeField] int cost = 150;
        [SerializeField] string placeName = "Balkon";
        [Tooltip("Glowing pad shown while the platform is empty.")]
        [SerializeField] GameObject emptyVisual;

        public readonly NetworkVariable<bool> Occupied = new(false);

        Structure placed;

        public string PlaceName => placeName;

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            Occupied.OnValueChanged += OnChanged;
            Refresh();
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            Occupied.OnValueChanged -= OnChanged;
        }

        void OnChanged(bool a, bool b) => Refresh();

        void Refresh()
        {
            if (emptyVisual != null) emptyVisual.SetActive(!Occupied.Value);
        }

        void Update()
        {
            if (!IsServer || !IsSpawned || !Occupied.Value) return;
            if (placed == null || !placed.IsSpawned) Occupied.Value = false;
        }

        public override bool Describe(PlayerLife who, out string text, out int price)
        {
            price = cost;
            text = Occupied.Value || turret == null ? null : $"{placeName}ga turret o'rnatish";
            return text != null;
        }

        public override void ServerUse(PlayerLife who)
        {
            if (Occupied.Value || turret == null || turret.prefab == null) return;
            if (!Charge(who, cost)) return;
            ServerPlace();
            Gm?.Announce($"{placeName}ga turret o'rnatildi (-{cost}).");
        }

        /// <summary>Server: spawn the turret (also used by AutoPilot).</summary>
        public Structure ServerPlace()
        {
            if (!IsServer || Occupied.Value || turret == null || turret.prefab == null) return placed;
            var go = Instantiate(turret.prefab, transform.position, transform.rotation);
            go.GetComponent<NetworkObject>().Spawn(true);
            placed = go.GetComponent<Structure>();
            Occupied.Value = true;
            return placed;
        }
    }
}
