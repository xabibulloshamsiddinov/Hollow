using System.Collections.Generic;
using UnityEngine;

namespace Hallow.Core
{
    /// <summary>Global tuning numbers. Created by Hallow > Setup Project.</summary>
    [CreateAssetMenu(menuName = "Hallow/Game Config")]
    public class GameConfig : ScriptableObject
    {
        [Header("Rules")]
        public float buildingMaxHp = 2000f;
        public float playerMaxHp = 100f;
        public float respawnSeconds = 10f;
        public int startCoins = 150;
        public float firstBuildPhase = 30f;
        public float buildPhase = 20f;
        public int maxAliveZombies = 30;

        [Header("Content")]
        public List<WaveConfig> waves = new();
        public List<Enemies.ZombieDefinition> zombies = new();
        public List<Building.BuildableDefinition> buildables = new();

        public Enemies.ZombieDefinition Zombie(ZombieKind kind)
        {
            foreach (var z in zombies)
                if (z != null && z.kind == kind) return z;
            return null;
        }

        public Building.BuildableDefinition Buildable(BuildKind kind)
        {
            foreach (var b in buildables)
                if (b != null && b.kind == kind) return b;
            return null;
        }
    }
}
