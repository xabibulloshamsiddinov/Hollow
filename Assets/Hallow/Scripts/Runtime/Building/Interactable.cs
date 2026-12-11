using System.Collections.Generic;
using Hallow.Core;
using Hallow.Player;
using Unity.Netcode;
using UnityEngine;

namespace Hallow.Building
{
    /// <summary>Something a player uses with E: a breach to repair or upgrade, a locked room, a turret
    /// mount, the generator consoles, the armory, a gift under the tree. The local
    /// <see cref="PlayerInteractor"/> picks the one in front of the camera and shows
    /// <see cref="Describe"/> on the HUD; the server runs <see cref="ServerUse"/>.</summary>
    public abstract class Interactable : NetworkBehaviour
    {
        public static readonly List<Interactable> All = new();

        [SerializeField] protected float useRange = 2.6f;
        [Tooltip("Where the player has to look / stand (defaults to this transform).")]
        [SerializeField] protected Transform point;

        public Vector3 Point => point != null ? point.position : transform.position;
        public float UseRange => useRange;

        /// <summary>What E does for this player right now. False = nothing to offer (no prompt).
        /// cost &lt; 0 means free.</summary>
        public abstract bool Describe(PlayerLife who, out string text, out int cost);

        /// <summary>Server: do it. Check again and charge coins here.</summary>
        public abstract void ServerUse(PlayerLife who);

        public override void OnNetworkSpawn()
        {
            if (!All.Contains(this)) All.Add(this);
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
        }

        public override void OnDestroy()
        {
            All.Remove(this);
            base.OnDestroy();
        }

        protected static GameManager Gm => GameManager.Instance;

        /// <summary>Server: take coins from the shared purse, or tell the player it is not enough.</summary>
        protected static bool Charge(PlayerLife who, int cost)
        {
            var gm = Gm;
            if (gm == null) return false;
            if (cost <= 0 || gm.ServerTrySpend(cost)) return true;
            Tell(who, $"Tanga yetmaydi ({cost} kerak).");
            return false;
        }

        /// <summary>Server: a message for this player only (bots have no screen).</summary>
        protected static void Tell(PlayerLife who, string text)
        {
            if (who == null || who.IsBot || Gm == null) return;
            Gm.AnnounceTo(who.OwnerClientId, text);
        }
    }
}
