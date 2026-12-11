using Hallow.Player;
using UnityEngine;

namespace Hallow.Building
{
    /// <summary>Inside the armory (a <see cref="RoomLock"/> room): the gun rack sells the machine gun (it takes
    /// the AK-47's slot of the Q loadout); the crate sells grenades.</summary>
    public class ArmoryRack : Interactable
    {
        public enum Kind : byte { Guns, Grenades }

        [SerializeField] Kind kind;
        [SerializeField] RoomLock roomLock;
        [SerializeField] int machineGunCost = 450;
        [SerializeField] int grenadeCost = 90;
        [SerializeField] int grenadesPerBuy = 3;

        bool Open => roomLock == null || roomLock.Unlocked.Value;

        public override bool Describe(PlayerLife who, out string text, out int cost)
        {
            text = null;
            cost = 0;
            if (!Open || who == null) return false;
            var w = who.GetComponent<PlayerWeapon>();
            if (w == null) return false;
            if (kind == Kind.Grenades)
            {
                if (w.Grenades.Value >= PlayerWeapon.MaxGrenades) return false;
                cost = grenadeCost;
                text = $"Granatalar olish (+{grenadesPerBuy})";
                return true;
            }
            if (w.Heavy.Value) return false;
            cost = machineGunCost;
            text = $"{PlayerWeapon.Tiers[PlayerWeapon.MachineGun].name} olish (AK-47 o'rniga)";
            return true;
        }

        public override void ServerUse(PlayerLife who)
        {
            if (!Describe(who, out _, out int cost) || !Charge(who, cost)) return;
            var w = who.GetComponent<PlayerWeapon>();
            if (kind == Kind.Grenades)
            {
                int n = w.ServerAddGrenades(grenadesPerBuy);
                Tell(who, $"+{n} granata (G tugmasi bilan otiladi).");
                return;
            }
            if (w.ServerUnlockHeavy()) Tell(who, $"Yangi qurol: {PlayerWeapon.Tiers[PlayerWeapon.MachineGun].name}! (Q bilan almashtiring)");
        }
    }
}
