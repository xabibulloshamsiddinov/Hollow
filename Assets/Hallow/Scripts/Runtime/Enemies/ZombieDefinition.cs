using Hallow.Core;
using UnityEngine;

namespace Hallow.Enemies
{
    /// <summary>Stats of one zombie type. Animation timings come from the
    /// anim_meta.json written by the Blender pipeline (filled in by Setup Project).</summary>
    [CreateAssetMenu(menuName = "Hallow/Zombie Definition")]
    public class ZombieDefinition : ScriptableObject
    {
        public ZombieKind kind;
        public string displayName = "Zombi";
        public GameObject prefab;

        [Header("Stats")]
        public float maxHp = 100f;
        public float moveSpeed = 1.6f;
        public float attackDamage = 10f;
        public float attackRange = 1.6f;
        public float attackCooldown = 1.2f;
        public float aggroRadius = 8f;
        public float structureRadius = 6f;
        public int reward = 10;

        [Header("Ranged (Spitter)")]
        public bool ranged;
        public float preferredRange = 18f;
        public float projectileSpeed = 16f;
        public float projectileSplash = 1.2f;

        [Header("Boss")]
        public float slamRadius = 3.5f;
        public float slamDamage = 35f;
        public float slamCooldown = 6f;

        [Header("Animation (from anim_meta.json)")]
        public float walkGroundSpeed = 1.0f;
        public float attackClipSeconds = 1f;
        public float attackHitTime = 0.45f;
        public float specialClipSeconds = 1f;
        public float specialEventTime = 0.55f;
        public float deathClipSeconds = 1.6f;
        public float modelScale = 1f;
    }
}
