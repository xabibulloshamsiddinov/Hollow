using System.Collections.Generic;
using Hallow.Combat;
using Hallow.Core;
using Hallow.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace Hallow.Building
{
    /// <summary>A boarded-up ground floor door or window. Zombies outside break it (its Health), then
    /// walk in: the NavMeshObstacle that seals the opening switches off. From inside, E repairs it,
    /// boards it up again or upgrades it: planks -> metal shutter -> steel plate.
    /// transform.forward points out of the building.</summary>
    [RequireComponent(typeof(Health))]
    public class Breach : Interactable
    {
        public static readonly List<Breach> Active = new();

        public static readonly string[] LevelNames = { "Taxtalar", "Metall jalyuzi", "Po'lat plita" };
        public static readonly float[] LevelHp = { 350f, 800f, 1500f };
        public static readonly int[] UpgradeCost = { 0, 120, 240 };   // to reach level i + 1
        public static readonly int[] RepairCost = { 40, 70, 110 };    // full repair at level i + 1

        [SerializeField] string displayName = "Deraza";
        [SerializeField] float width = 3f;
        [SerializeField] BoxCollider barrier;
        [SerializeField] NavMeshObstacle obstacle;
        [Tooltip("Boards / shutter / steel, by level.")]
        [SerializeField] GameObject[] levelVisuals;
        [SerializeField] GameObject brokenVisual;

        public readonly NetworkVariable<byte> Level = new(1);

        public Health Health { get; private set; }
        public bool IsOpen => Health != null && Health.IsDead;
        public string DisplayName => displayName;
        public Vector3 Outward => transform.forward;
        public BoxCollider Barrier => barrier;
        public float Width => width;
        public int LevelIndex => Mathf.Clamp(Level.Value, 1, LevelNames.Length) - 1;

        /// <summary>Zombies currently assigned to this breach (server, spreads them out).</summary>
        [System.NonSerialized] public int Claims;

        void Awake()
        {
            Health = GetComponent<Health>();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (!Active.Contains(this)) Active.Add(this);
            Level.OnValueChanged += OnLevel;
            Health.HpChanged += OnHp;
            if (IsServer)
            {
                Health.SetMax(LevelHp[LevelIndex]);
                Health.ServerDied += OnBroken;
            }
            Refresh();
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            Active.Remove(this);
            Level.OnValueChanged -= OnLevel;
            Health.HpChanged -= OnHp;
            if (IsServer) Health.ServerDied -= OnBroken;
        }

        void OnLevel(byte a, byte b) => Refresh();

        void OnHp(float oldHp, float newHp)
        {
            if ((oldHp <= 0f) != (newHp <= 0f)) Refresh();
        }

        void Refresh()
        {
            bool open = IsOpen;
            for (int i = 0; levelVisuals != null && i < levelVisuals.Length; i++)
                if (levelVisuals[i] != null) levelVisuals[i].SetActive(!open && i == LevelIndex);
            if (brokenVisual != null) brokenVisual.SetActive(open);
            if (barrier != null) barrier.enabled = !open;
            if (obstacle != null) obstacle.enabled = !open;
        }

        void OnBroken(ulong attacker)
        {
            var c = barrier != null ? barrier.bounds.center : transform.position + Vector3.up;
            FxManager.Instance?.Impact(c, Outward, ImpactKind.Explosion);
            Gm?.Announce($"{displayName} buzildi! Zombilar ichkariga kirmoqda!");
            Refresh();
        }

        /// <summary>Where a zombie stands to hit this breach (spread along the opening by `salt`).</summary>
        public Vector3 ApproachPoint(int salt)
        {
            float side = ((salt & 7) / 7f - 0.5f) * width * 0.7f;
            float depth = 0.75f + ((salt >> 3) % 3) * 0.45f;
            return transform.position + Outward * depth + transform.right * side;
        }

        /// <summary>Server: board up / repair fully (used by the repair-kit gift).</summary>
        public void ServerRestoreAll()
        {
            if (!IsServer) return;
            Health.ServerRestore();
            Refresh();
        }

        bool Blocked()
        {
            if (barrier == null) return false;
            var b = barrier.bounds;
            return Physics.CheckBox(b.center, b.extents + new Vector3(0.2f, 0f, 0.2f), Quaternion.identity,
                Layers.Mask(Layers.Player, Layers.Zombie), QueryTriggerInteraction.Ignore);
        }

        public override bool Describe(PlayerLife who, out string text, out int cost)
        {
            int li = LevelIndex;
            if (IsOpen)
            {
                cost = RepairCost[li] + 20;
                text = $"{displayName}ni qayta yopish ({LevelNames[li]})";
                return true;
            }
            float frac = Health.Fraction;
            if (frac < 0.995f)
            {
                cost = Mathf.Max(5, Mathf.CeilToInt((1f - frac) * RepairCost[li]));
                text = $"{displayName}ni ta'mirlash ({Mathf.RoundToInt(frac * 100f)}%)";
                return true;
            }
            if (li + 1 < LevelNames.Length)
            {
                cost = UpgradeCost[li + 1];
                text = $"{displayName}: {LevelNames[li + 1].ToLowerInvariant()} qo'yish";
                return true;
            }
            text = null;
            cost = 0;
            return false;
        }

        public override void ServerUse(PlayerLife who)
        {
            if (!Describe(who, out _, out int cost)) return;
            int li = LevelIndex;
            if (IsOpen)
            {
                if (Blocked())
                {
                    Tell(who, "Teshik oldida kimdir turibdi: avval uni tozalang!");
                    return;
                }
                if (!Charge(who, cost)) return;
                Health.ServerRestore();
                Refresh();
                Tell(who, $"{displayName} yopildi (-{cost}).");
                return;
            }
            if (Health.Fraction < 0.995f)
            {
                if (!Charge(who, cost)) return;
                Health.ServerRestore();
                Tell(who, $"{displayName} ta'mirlandi (-{cost}).");
                return;
            }
            if (!Charge(who, cost)) return;
            Level.Value = (byte)(li + 2);
            Health.SetMax(LevelHp[li + 1]);
            Gm?.Announce($"{displayName}: {LevelNames[li + 1]} o'rnatildi.");
        }
    }
}
