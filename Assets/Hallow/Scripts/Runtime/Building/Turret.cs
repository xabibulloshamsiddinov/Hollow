using Hallow.Combat;
using Hallow.Core;
using Hallow.Enemies;
using Hallow.Player;
using Unity.Netcode;
using UnityEngine;

namespace Hallow.Building
{
    /// <summary>Automatic turret. The server picks the closest visible zombie, turns and
    /// fires (machine gun = hitscan, cannon = ballistic shell with splash). The aim is
    /// synced so both players see the head turn. E on a turret repairs it or upgrades it
    /// (levels 1-3: more damage, fire rate, range and armour); the generator's power adds fire rate.</summary>
    [RequireComponent(typeof(Structure))]
    public class Turret : Interactable
    {
        public const int MaxLevel = 3;
        static readonly int[] UpgradeCost = { 0, 200, 350 };

        [SerializeField] Transform yawPivot;
        [SerializeField] Transform pitchPivot;
        [SerializeField] Transform muzzle;
        [SerializeField] float turnSpeed = 240f;
        [Tooltip("Extra armour / barrels: element i is shown from level i + 2.")]
        [SerializeField] GameObject[] levelParts;

        public readonly NetworkVariable<Vector2> Aim = new(Vector2.zero); // yaw, pitch (degrees)
        public readonly NetworkVariable<byte> Level = new(1);

        Structure structure;
        ZombieAI target;
        float nextShot, nextSearch;
        Vector2 shownAim;

        BuildableDefinition Def => structure.Def;
        bool IsCannon => Def != null && Def.aoeRadius > 0f;
        int Lv => Mathf.Clamp(Level.Value, 1, MaxLevel);
        public float Damage => Def.damage * (1f + 0.5f * (Lv - 1));
        public float Range => Def.range + 5f * (Lv - 1);
        public float FireRate
        {
            get
            {
                float r = Def.fireRate * (1f + 0.35f * (Lv - 1));
                var b = CampusBuilding.Instance;
                return b != null && b.Powered.Value ? r * 1.2f : r;
            }
        }

        void Awake()
        {
            structure = GetComponent<Structure>();
            useRange = 3f;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            float yaw = transform.eulerAngles.y;
            if (IsServer) Aim.Value = new Vector2(yaw, 0f);
            shownAim = new Vector2(yaw, 0f);
            Level.OnValueChanged += OnLevel;
            ShowLevel();
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            Level.OnValueChanged -= OnLevel;
        }

        void OnLevel(byte a, byte b) => ShowLevel();

        void ShowLevel()
        {
            for (int i = 0; levelParts != null && i < levelParts.Length; i++)
                if (levelParts[i] != null) levelParts[i].SetActive(Lv >= i + 2);
        }

        // ------------------------------------------------------------ upgrades

        public override bool Describe(PlayerLife who, out string text, out int cost)
        {
            text = null;
            cost = 0;
            if (Def == null || structure.Health.IsDead) return false;
            string name = Def.displayName;
            float frac = structure.Health.Fraction;
            if (frac < 0.98f)
            {
                cost = Mathf.Max(5, Mathf.CeilToInt((1f - frac) * 60f * Lv));
                text = $"{name}ni ta'mirlash ({Mathf.RoundToInt(frac * 100f)}%)";
                return true;
            }
            if (Lv < MaxLevel)
            {
                cost = UpgradeCost[Lv];
                text = $"{name}: {Lv + 1}-darajaga kuchaytirish";
                return true;
            }
            return false;
        }

        public override void ServerUse(PlayerLife who)
        {
            if (!Describe(who, out _, out int cost) || !Charge(who, cost)) return;
            if (structure.Health.Fraction < 0.98f)
            {
                structure.Health.ServerRestore();
                Tell(who, $"{Def.displayName} ta'mirlandi (-{cost}).");
                return;
            }
            ServerUpgrade();
            Gm?.Announce($"{Def.displayName} {Lv}-darajaga ko'tarildi!");
        }

        /// <summary>Server: one level up (also used by AutoPilot).</summary>
        public void ServerUpgrade()
        {
            if (!IsServer || Lv >= MaxLevel) return;
            Level.Value = (byte)(Lv + 1);
            structure.Health.SetMax(Def.maxHp * (1f + 0.5f * (Lv - 1)));
            ShowLevel();
        }

        // ------------------------------------------------------------ shooting

        void Update()
        {
            if (IsServer && IsSpawned) ServerThink();
            shownAim.x = Mathf.MoveTowardsAngle(shownAim.x, Aim.Value.x, turnSpeed * 1.5f * Time.deltaTime);
            shownAim.y = Mathf.MoveTowardsAngle(shownAim.y, Aim.Value.y, turnSpeed * 1.5f * Time.deltaTime);
            if (yawPivot != null) yawPivot.rotation = Quaternion.Euler(0f, shownAim.x, 0f);
            if (pitchPivot != null) pitchPivot.localRotation = Quaternion.Euler(shownAim.y, 0f, 0f);
        }

        void ServerThink()
        {
            var gm = GameManager.Instance;
            if (Def == null || (gm != null && gm.State.Value != GameState.Combat)) return;
            if (Time.time >= nextSearch || target == null || !target.IsAlive || OutOfRange(target))
            {
                nextSearch = Time.time + 0.3f;
                target = FindTarget();
            }
            if (target == null) return;

            Vector3 origin = Muzzle();
            Vector3 aimPoint = target.transform.position + Vector3.up * 1.1f;
            Vector3 d = aimPoint - origin;
            float wantYaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float wantPitch = -Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg;
            if (IsCannon) wantPitch -= 8f;
            var a = Aim.Value;
            a.x = Mathf.MoveTowardsAngle(a.x, wantYaw, turnSpeed * Time.deltaTime);
            a.y = Mathf.MoveTowardsAngle(a.y, wantPitch, turnSpeed * Time.deltaTime);
            Aim.Value = a;
            if (Mathf.Abs(Mathf.DeltaAngle(a.x, wantYaw)) > 6f || Time.time < nextShot) return;

            nextShot = Time.time + 1f / Mathf.Max(0.1f, FireRate);
            var fx = FxManager.Instance;
            if (IsCannon)
            {
                if (fx != null)
                    fx.ServerLaunch(origin, ZombieAI.Ballistic(origin, target.transform.position, 22f), Damage, Def.aoeRadius,
                        Team.Zombies, FxStyle.Shell);
                return;
            }
            Vector3 dir = (aimPoint - origin).normalized + Random.insideUnitSphere * 0.02f;
            if (Physics.Raycast(origin, dir, out var hit, Range * 1.2f, Layers.ShotMask, QueryTriggerInteraction.Ignore))
            {
                var h = Health.Of(hit.collider);
                bool zombie = h != null && h.Team == Team.Zombies;
                if (zombie) h.ServerDamage(Damage);
                fx?.Shot(origin, hit.point, FxStyle.Turret, zombie ? ImpactKind.Blood : ImpactKind.Dust, true);
            }
            else
            {
                fx?.Shot(origin, origin + dir * Range, FxStyle.Turret, ImpactKind.Dust, false);
            }
        }

        Vector3 Muzzle() => muzzle != null ? muzzle.position : transform.position + Vector3.up * 1.2f;

        bool OutOfRange(ZombieAI z)
        {
            Vector3 d = z.transform.position - transform.position;
            d.y = 0f;
            return d.sqrMagnitude > Range * Range;
        }

        ZombieAI FindTarget()
        {
            ZombieAI best = null;
            float bestD = Range * Range;
            Vector3 origin = Muzzle();
            foreach (var z in ZombieAI.Active)
            {
                if (z == null || !z.IsAlive) continue;
                Vector3 d = z.transform.position - transform.position;
                d.y = 0f;
                float sq = d.sqrMagnitude;
                if (sq > bestD) continue;
                if (Physics.Linecast(origin, z.transform.position + Vector3.up, Layers.Mask(Layers.Environment, Layers.Building),
                        QueryTriggerInteraction.Ignore)) continue;
                bestD = sq;
                best = z;
            }
            return best;
        }
    }
}
