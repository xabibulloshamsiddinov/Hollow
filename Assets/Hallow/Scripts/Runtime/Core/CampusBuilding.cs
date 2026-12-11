using System.Collections.Generic;
using Hallow.Combat;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace Hallow.Core
{
    /// <summary>The heart of the Millat Umidi University building: the generator room on the ground floor.
    /// Zombies that get inside walk to attack slots around the generator; if it is destroyed the game is
    /// lost. Its consoles repair it, reinforce it (+max HP) and power the building's lights
    /// (<see cref="Powered"/>, which also speeds up turrets).</summary>
    [RequireComponent(typeof(Health))]
    public class CampusBuilding : NetworkBehaviour
    {
        public static CampusBuilding Instance { get; private set; }

        public const int MaxArmor = 3;
        public static readonly int[] ReinforceCost = { 250, 400, 600 };
        public const float ReinforceHp = 500f;
        public const int PowerCost = 250;

        [Tooltip("Box around the generator (attack slots and distance checks).")]
        [SerializeField] BoxCollider footprint;
        [SerializeField] float slotSpacing = 2.2f;
        [SerializeField] float slotOffset = 1.0f;
        [SerializeField] GameObject[] damageSmoke;
        [Tooltip("The whole building: zombies inside it go for the generator.")]
        [SerializeField] Bounds interior = new(Vector3.zero, Vector3.one);
        [SerializeField] Light[] powerLights;
        [SerializeField] Light[] emergencyLights;
        [SerializeField] Renderer[] powerGlow;
        [SerializeField] Material glowOn;
        [SerializeField] Material glowOff;
        [Tooltip("Armour plates shown per reinforcement level (element i from level i + 1).")]
        [SerializeField] GameObject[] armorParts;

        public readonly NetworkVariable<bool> Powered = new(false);
        public readonly NetworkVariable<byte> Armor = new(0);

        readonly List<Vector3> slots = new();
        int[] claims;

        public Health Health { get; private set; }
        public BoxCollider Footprint => footprint;
        public IReadOnlyList<Vector3> Slots => slots;
        public Bounds Interior => interior;

        public bool IsInside(Vector3 p) => interior.Contains(p);

        void Awake()
        {
            Instance = this;
            Health = GetComponent<Health>();
        }

        public override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        public override void OnNetworkSpawn()
        {
            BuildSlots();
            Health.HpChanged += OnHp;
            Powered.OnValueChanged += OnPower;
            Armor.OnValueChanged += OnArmor;
            OnHp(0, Health.Hp.Value);
            ShowPower();
            ShowArmor();
        }

        public override void OnNetworkDespawn()
        {
            Health.HpChanged -= OnHp;
            Powered.OnValueChanged -= OnPower;
            Armor.OnValueChanged -= OnArmor;
        }

        void OnPower(bool a, bool b) => ShowPower();

        // ------------------------------------------------------------ light culling
        // ~150 room lights are on all the time; drawing them all costs half the frame rate, so only the ones
        // near the camera (the player only ever sees a few rooms) are switched on.

        const float CullRange = 14f;
        const int MaxLights = 12;
        float nextCull;
        static readonly List<(float d, Light l)> Near = new();
        static readonly Camera[] Cams = new Camera[8];

        static void Collect(Light[] lights, bool wanted, Vector3 c)
        {
            if (lights == null) return;
            foreach (var l in lights)
            {
                if (l == null) continue;
                float d = (l.transform.position - c).sqrMagnitude;
                float r = CullRange + l.range;
                if (wanted && d < r * r) Near.Add((d, l));
                else if (l.enabled) l.enabled = false;
            }
        }

        void Update()
        {
            if (Time.time < nextCull || powerLights == null) return;
            nextCull = Time.time + 0.25f;
            // the player's camera is not tagged MainCamera: take the enabled camera drawn last
            Camera cam = null;
            int n = Camera.GetAllCameras(Cams);
            for (int i = 0; i < n; i++)
                if (Cams[i] != null && Cams[i].targetTexture == null && (cam == null || Cams[i].depth >= cam.depth))
                    cam = Cams[i];
            if (cam == null) return;
            Vector3 c = cam.transform.position;
            Near.Clear();
            Collect(powerLights, true, c);
            Collect(emergencyLights, !Powered.Value, c);
            Near.Sort((x, y) => x.d.CompareTo(y.d));
            for (int i = 0; i < Near.Count; i++)
            {
                bool on = i < MaxLights;
                if (Near[i].l.enabled != on) Near[i].l.enabled = on;
            }
        }
        void OnArmor(byte a, byte b) => ShowArmor();

        float[] baseIntensity;

        /// <summary>The lights are always on (the building must not be dark inside); the generator's power
        /// brings them to full brightness and switches the red emergency lamps off.</summary>
        void ShowPower()
        {
            bool on = Powered.Value;
            if (powerLights != null)
            {
                if (baseIntensity == null)
                {
                    baseIntensity = new float[powerLights.Length];
                    for (int i = 0; i < powerLights.Length; i++)
                        baseIntensity[i] = powerLights[i] != null ? powerLights[i].intensity : 0f;
                }
                for (int i = 0; i < powerLights.Length; i++)
                {
                    var l = powerLights[i];
                    if (l == null) continue;
                    l.intensity = baseIntensity[i] * (on ? 1f : 0.65f);
                }
            }
            nextCull = 0f;
            if (emergencyLights != null)
                foreach (var l in emergencyLights)
                    if (l != null) l.enabled = !on;
            if (powerGlow != null && glowOn != null && glowOff != null)
                foreach (var r in powerGlow)
                    if (r != null) r.sharedMaterial = on ? glowOn : glowOff;
        }

        void ShowArmor()
        {
            for (int i = 0; armorParts != null && i < armorParts.Length; i++)
                if (armorParts[i] != null) armorParts[i].SetActive(Armor.Value >= i + 1);
        }

        // ------------------------------------------------------------ server upgrades

        public int RepairCost => Mathf.Max(10, Mathf.CeilToInt((1f - Health.Fraction) * 250f));

        public void ServerRepair() => Health.ServerRestore();

        public bool ServerReinforce()
        {
            if (!IsServer || Armor.Value >= MaxArmor) return false;
            Armor.Value++;
            Health.SetMax(Health.MaxHp + ReinforceHp, false);
            Health.ServerHeal(ReinforceHp);
            ShowArmor();
            return true;
        }

        public bool ServerPower()
        {
            if (!IsServer || Powered.Value) return false;
            Powered.Value = true;
            ShowPower();
            return true;
        }

        void OnHp(float oldHp, float newHp)
        {
            if (damageSmoke == null) return;
            float f = Health.Fraction;
            for (int i = 0; i < damageSmoke.Length; i++)
            {
                if (damageSmoke[i] == null) continue;
                float threshold = 1f - (i + 1f) / (damageSmoke.Length + 1f);
                damageSmoke[i].SetActive(f < threshold);
            }
        }

        void BuildSlots()
        {
            slots.Clear();
            if (footprint == null) return;
            var b = footprint.bounds;
            float y = b.min.y;
            float hx = b.extents.x + slotOffset, hz = b.extents.z + slotOffset;
            void Edge(Vector3 a, Vector3 c)
            {
                float len = Vector3.Distance(a, c);
                int n = Mathf.Max(1, Mathf.FloorToInt(len / slotSpacing));
                for (int i = 0; i <= n; i++)
                {
                    Vector3 p = Vector3.Lerp(a, c, i / (float)n);
                    if (NavMesh.SamplePosition(p, out var hit, 1.5f, NavMesh.AllAreas)) slots.Add(hit.position);
                }
            }
            Vector3 c0 = new(b.center.x - hx, y, b.center.z - hz);
            Vector3 c1 = new(b.center.x + hx, y, b.center.z - hz);
            Vector3 c2 = new(b.center.x + hx, y, b.center.z + hz);
            Vector3 c3 = new(b.center.x - hx, y, b.center.z + hz);
            Edge(c0, c1);
            Edge(c1, c2);
            Edge(c2, c3);
            Edge(c3, c0);
            claims = new int[slots.Count];
        }

        /// <summary>A free-ish attack slot near `from`. Call ReleaseSlot when done.</summary>
        public int ClaimSlot(Vector3 from)
        {
            if (slots.Count == 0) return -1;
            int best = -1;
            float bestScore = float.MaxValue;
            for (int i = 0; i < slots.Count; i++)
            {
                float score = (slots[i] - from).sqrMagnitude + claims[i] * 36f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }
            claims[best]++;
            return best;
        }

        public void ReleaseSlot(int index)
        {
            if (claims != null && index >= 0 && index < claims.Length && claims[index] > 0) claims[index]--;
        }

        public Vector3 SlotPosition(int index, Vector3 fallbackFrom)
        {
            if (index >= 0 && index < slots.Count) return slots[index];
            return ClosestPoint(fallbackFrom);
        }

        public Vector3 ClosestPoint(Vector3 from)
        {
            return footprint != null ? footprint.ClosestPoint(from) : transform.position;
        }

        public float DistanceTo(Vector3 from)
        {
            Vector3 p = ClosestPoint(from);
            p.y = from.y;
            return Vector3.Distance(p, from);
        }
    }
}
