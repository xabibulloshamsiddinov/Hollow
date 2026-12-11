using Hallow.Core;
using UnityEngine;

namespace Hallow.Building
{
    /// <summary>A thing players can buy and place: turret or barricade.</summary>
    [CreateAssetMenu(menuName = "Hallow/Buildable Definition")]
    public class BuildableDefinition : ScriptableObject
    {
        public BuildKind kind;
        public string displayName = "Turret";
        public int cost = 100;
        public GameObject prefab;
        public float maxHp = 250f;
        [Tooltip("Placement footprint (metres).")]
        public Vector3 size = new(1.6f, 1.6f, 1.6f);

        [Header("Turret")]
        public float range = 15f;
        public float damage = 8f;
        public float fireRate = 6f;
        public float aoeRadius;
    }
}
