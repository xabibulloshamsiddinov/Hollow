using Hallow.Core;
using Hallow.Player;
using UnityEngine;

namespace Hallow.Building
{
    /// <summary>A control panel in the generator room: repair the generator, reinforce it
    /// (+max HP, armour plates) or switch the building's lights on (powered turrets fire faster).</summary>
    public class HeartConsole : Interactable
    {
        public enum Kind : byte { Repair, Reinforce, Power }

        [SerializeField] Kind kind;

        public Kind Action => kind;

        public override bool Describe(PlayerLife who, out string text, out int cost)
        {
            text = null;
            cost = 0;
            var b = CampusBuilding.Instance;
            if (b == null || b.Health.IsDead) return false;
            switch (kind)
            {
                case Kind.Repair:
                    if (b.Health.Fraction > 0.995f) return false;
                    cost = b.RepairCost;
                    text = $"Generatorni ta'mirlash ({Mathf.RoundToInt(b.Health.Fraction * 100f)}%)";
                    return true;
                case Kind.Reinforce:
                    if (b.Armor.Value >= CampusBuilding.MaxArmor) return false;
                    cost = CampusBuilding.ReinforceCost[b.Armor.Value];
                    text = $"Generatorni mustahkamlash: +{CampusBuilding.ReinforceHp:0} HP ({b.Armor.Value + 1}/{CampusBuilding.MaxArmor})";
                    return true;
                default:
                    if (b.Powered.Value) return false;
                    cost = CampusBuilding.PowerCost;
                    text = "Generatorni ishga tushirish: binoda chiroq yonadi, turretlar tezroq otadi";
                    return true;
            }
        }

        public override void ServerUse(PlayerLife who)
        {
            var b = CampusBuilding.Instance;
            if (b == null || !Describe(who, out _, out int cost) || !Charge(who, cost)) return;
            switch (kind)
            {
                case Kind.Repair:
                    b.ServerRepair();
                    Tell(who, $"Generator ta'mirlandi (-{cost}).");
                    break;
                case Kind.Reinforce:
                    b.ServerReinforce();
                    Gm?.Announce($"Generator mustahkamlandi! Maks. HP {b.Health.MaxHp:0}");
                    break;
                default:
                    b.ServerPower();
                    Gm?.Announce("Generator ishga tushdi: binoda chiroqlar yondi!");
                    break;
            }
        }
    }
}
