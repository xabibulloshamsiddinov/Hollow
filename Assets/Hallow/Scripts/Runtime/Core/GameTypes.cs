using System;
using UnityEngine;

namespace Hallow.Core
{
    public enum GameState : byte { Lobby, Build, Combat, Victory, Defeat }

    public enum ZombieKind : byte { Walker, Tank, Spitter, Boss }

    public enum BuildKind : byte { MgTurret, Cannon, Barricade }

    public enum GiftReward : byte { Coins, Weapon, Grenades, Medkit, RepairKit }

    /// <summary>Physics layers (indices are created by Hallow > Setup Project).</summary>
    public static class Layers
    {
        public const int Environment = 6;
        public const int Player = 7;
        public const int Zombie = 8;
        public const int Structure = 9;
        public const int Building = 10;
        public const int Ghost = 11;
        /// <summary>Breach boards, locked doors: block players, not bullets; left out of the navmesh bake
        /// (a NavMeshObstacle carves the opening while it is closed).</summary>
        public const int Barrier = 12;
        /// <summary>Window glass and railings: block players, not bullets; baked into the navmesh.</summary>
        public const int Glass = 13;
        /// <summary>Outer doors (breaches): players walk through them, zombies have to break them (the closed
        /// door is a carving NavMeshObstacle for them); not hit by bullets, left out of the navmesh bake.</summary>
        public const int Door = 14;

        public static readonly string[] Names =
        {
            null, null, null, null, null, null,
            "Environment", "Player", "Zombie", "Structure", "Building", "Ghost", "Barrier", "Glass", "Door",
        };

        public static int Mask(params int[] layers)
        {
            int m = 0;
            foreach (var l in layers) m |= 1 << l;
            return m;
        }

        /// <summary>What a bullet can hit.</summary>
        public static int ShotMask => Mask(0, Environment, Zombie, Structure, Building);

        /// <summary>Things that block building placement.</summary>
        public static int BlockMask => Mask(Player, Zombie, Structure, Building, Environment, Barrier, Glass, Door);

        public static int GroundMask => Mask(0, Environment);
    }

    /// <summary>Shared coin purse (pure logic, used by GameManager and tests).</summary>
    [Serializable]
    public class Wallet
    {
        public int Coins { get; private set; }

        public Wallet(int start = 0) { Coins = Mathf.Max(0, start); }

        public void Add(int amount)
        {
            if (amount > 0) Coins += amount;
        }

        public bool CanAfford(int cost) => cost >= 0 && Coins >= cost;

        public bool TrySpend(int cost)
        {
            if (!CanAfford(cost)) return false;
            Coins -= cost;
            return true;
        }

        public void Set(int value) { Coins = Mathf.Max(0, value); }
    }
}
