using Hallow.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace Hallow.Building
{
    /// <summary>A locked door (a room or the stairs to a higher floor). E pays to open it for good:
    /// the door panel disappears and its NavMeshObstacle stops sealing the way.</summary>
    public class RoomLock : Interactable
    {
        [SerializeField] string roomName = "Xona";
        [SerializeField] int cost = 200;
        [SerializeField] string unlockMessage = "";
        [SerializeField] GameObject door;
        [SerializeField] NavMeshObstacle obstacle;
        [Tooltip("Shown only while unlocked (room lights, sign).")]
        [SerializeField] GameObject[] showWhenOpen;

        public readonly NetworkVariable<bool> Unlocked = new(false);

        public string RoomName => roomName;
        public int Cost => cost;

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            Unlocked.OnValueChanged += OnChanged;
            Refresh();
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            Unlocked.OnValueChanged -= OnChanged;
        }

        void OnChanged(bool a, bool b) => Refresh();

        void Refresh()
        {
            bool open = Unlocked.Value;
            if (door != null) door.SetActive(!open);
            if (obstacle != null) obstacle.enabled = !open;
            if (showWhenOpen != null)
                foreach (var go in showWhenOpen)
                    if (go != null) go.SetActive(open);
        }

        public override bool Describe(PlayerLife who, out string text, out int price)
        {
            price = cost;
            text = Unlocked.Value ? null : $"{roomName}ni ochish";
            return !Unlocked.Value;
        }

        public override void ServerUse(PlayerLife who)
        {
            if (Unlocked.Value || !Charge(who, cost)) return;
            Unlocked.Value = true;
            Refresh();
            Gm?.Announce($"{roomName} ochildi!{(string.IsNullOrEmpty(unlockMessage) ? "" : " " + unlockMessage)}");
        }

        /// <summary>Server, tests / AutoPilot: open without paying.</summary>
        public void ServerForceUnlock()
        {
            if (!IsServer || Unlocked.Value) return;
            Unlocked.Value = true;
            Refresh();
        }
    }
}
