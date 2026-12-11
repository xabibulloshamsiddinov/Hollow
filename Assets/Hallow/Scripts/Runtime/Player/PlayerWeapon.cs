using System;
using Hallow.Building;
using Hallow.Combat;
using Hallow.Core;
using Unity.Netcode;
using UnityEngine;

namespace Hallow.Player
{
    /// <summary>Hitscan rifle. The shooter does the raycast (fast feedback on LAN) and
    /// tells the server what it hit; the server clamps the damage and applies it.
    /// The AI teammate fires on the server itself (<see cref="BotTrigger"/>).
    /// Every player carries three guns and cycles them with Q: the AK-47, the M16 and the scoped sniper rifle
    /// (right mouse button: scope, long range). The machine gun (armory / gift) replaces the AK-47 slot.
    /// <see cref="Tier"/> is the gun in the hands (owner-written, so the swap is instant).
    /// Grenades (G) come from gifts and the armory.</summary>
    public class PlayerWeapon : NetworkBehaviour
    {
        public struct TierStats
        {
            public string name;
            public float damage, fireRate, spread, reload, range;
            public int magazine;
            /// <summary>Field of view while aiming (right mouse button).</summary>
            public float aimFov;
            /// <summary>Sniper: aiming shows the scope (no view model) and the shot is dead accurate.</summary>
            public bool scope;
            /// <summary>How many zombies one bullet goes through.</summary>
            public int pierce;
        }

        public const int Sniper = 0, M16 = 1, AK47 = 2, MachineGun = 3;

        public static readonly TierStats[] Tiers =
        {
            // the user's models (Asset/spec_assets): rifle, M16, AK-47, minigun
            new() { name = "Snayper", damage = 180f, fireRate = 1.2f, spread = 0.035f, reload = 2.4f, range = 400f, magazine = 6,
                aimFov = 12f, scope = true, pierce = 4 },
            new() { name = "M16 avtomati", damage = 30f, fireRate = 11f, spread = 0.007f, reload = 1.6f, range = 160f, magazine = 30,
                aimFov = 50f, pierce = 1 },
            new() { name = "AK-47 avtomati", damage = 38f, fireRate = 10f, spread = 0.009f, reload = 1.7f, range = 160f, magazine = 30,
                aimFov = 52f, pierce = 1 },
            new() { name = "Pulemyot", damage = 32f, fireRate = 18f, spread = 0.013f, reload = 3f, range = 160f, magazine = 150,
                aimFov = 56f, pierce = 2 },
        };

        public const int MaxGrenades = 9;
        const float GrenadeDamage = 260f, GrenadeRadius = 5.5f, GrenadeCooldown = 0.9f;

        [SerializeField] float headMultiplier = 2f;
        [SerializeField] float moveSpread = 0.03f;
        [SerializeField] Transform viewModel;
        [SerializeField] Transform muzzle;
        [SerializeField] Light muzzleLight;
        [Tooltip("Muzzle of the third-person rifle (tracer start for the bot teammate).")]
        [SerializeField] Transform worldMuzzle;
        [SerializeField] float botSpread = 0.02f;
        [Tooltip("Guns shown per tier on the first-person and third-person rigs (index = tier).")]
        [SerializeField] GameObject[] tierParts;
        [SerializeField] GameObject[] tierParts3P;
        [Tooltip("Muzzle of each tier's gun (first person / third person).")]
        [SerializeField] Transform[] tierMuzzles;
        [SerializeField] Transform[] tierMuzzles3P;

        /// <summary>The gun in the hands (index into <see cref="Tiers"/>); the owner switches it with Q.</summary>
        public readonly NetworkVariable<byte> Tier = new(AK47, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        /// <summary>Server: the machine gun is unlocked (it takes the AK-47's slot).</summary>
        public readonly NetworkVariable<bool> Heavy = new(false);
        public readonly NetworkVariable<byte> Grenades = new(0);

        /// <summary>Set by AutoPilot (automated tests): fire whenever a zombie is in front.</summary>
        public static bool AutoFire;
        /// <summary>Set by AutoPilot: hold the aim button (scope screenshots).</summary>
        public static bool ForceAim;

        public event Action<bool> LocalHit; // head?

        /// <summary>AI teammate (server): hold the trigger.</summary>
        public bool BotTrigger { get; set; }

        /// <summary>Zombie hits by AI teammates since start (logged by AutoPilot).</summary>
        public static int BotHits;

        PlayerController pc;
        PlayerLife life;
        BuildController build;
        readonly int[] ammoOf = new int[Tiers.Length];
        bool reloading;
        float baseFov = -1f, aimBlend;
        float reloadDone, nextShot, kick, nextGrenade, throwAnim;
        Vector3 vmRest;
        Quaternion vmRestRot;

        public int Ammo => ammoOf[Mathf.Clamp(Tier.Value, 0, Tiers.Length - 1)];
        int ammo
        {
            get => Ammo;
            set => ammoOf[Mathf.Clamp(Tier.Value, 0, Tiers.Length - 1)] = value;
        }

        /// <summary>The three guns carried, in Q order.</summary>
        public int[] Loadout => Heavy.Value ? HeavyLoadout : BaseLoadout;
        static readonly int[] BaseLoadout = { AK47, M16, Sniper }, HeavyLoadout = { MachineGun, M16, Sniper };

        /// <summary>Right mouse button held (owner).</summary>
        public bool Aiming { get; private set; }
        /// <summary>Looking through the sniper scope (the HUD draws it).</summary>
        public bool Scoped => Aiming && Stats.scope && aimBlend > 0.6f;
        /// <summary>Mouse look multiplier: slower while zoomed in.</summary>
        public float LookScale => baseFov > 0f && pc != null && pc.Cam != null ? pc.Cam.fieldOfView / baseFov : 1f;
        public int Magazine => Stats.magazine;
        public TierStats Stats => Tiers[Mathf.Clamp(Tier.Value, 0, Tiers.Length - 1)];
        public string WeaponName => Stats.name;
        public bool Reloading => reloading;
        public float ReloadProgress => reloading ? 1f - Mathf.Clamp01((reloadDone - Time.time) / Stats.reload) : 1f;

        void Awake()
        {
            pc = GetComponent<PlayerController>();
            life = GetComponent<PlayerLife>();
            build = GetComponent<BuildController>();
            for (int i = 0; i < Tiers.Length; i++) ammoOf[i] = Tiers[i].magazine;
            if (viewModel != null)
            {
                vmRest = viewModel.localPosition;
                vmRestRot = viewModel.localRotation;
            }
        }

        public override void OnNetworkSpawn()
        {
            for (int i = 0; i < Tiers.Length; i++) ammoOf[i] = Tiers[i].magazine;
            if (viewModel != null) viewModel.gameObject.SetActive(IsOwner && !pc.IsBot);
            if (muzzleLight != null) muzzleLight.enabled = false;
            Tier.OnValueChanged += OnTier;
            Heavy.OnValueChanged += OnHeavy;
            ShowTier();
        }

        public override void OnNetworkDespawn()
        {
            Tier.OnValueChanged -= OnTier;
            Heavy.OnValueChanged -= OnHeavy;
        }

        void OnTier(byte oldTier, byte newTier)
        {
            ShowTier();
            if (!IsOwner) return;
            reloading = false;
            nextShot = Mathf.Max(nextShot, Time.time + 0.3f); // drawing the gun
            throwAnim = 0.6f;
        }

        void OnHeavy(bool was, bool now)
        {
            if (!IsOwner || !now) return;
            ammoOf[MachineGun] = Tiers[MachineGun].magazine;
            if (Tier.Value == AK47) Tier.Value = MachineGun; // the new gun goes straight into the hands
        }

        /// <summary>Owner: next gun of the loadout (Q).</summary>
        public void NextWeapon()
        {
            if (!IsOwner) return;
            var l = Loadout;
            int i = Array.IndexOf(l, Tier.Value);
            Tier.Value = (byte)l[(i + 1) % l.Length];
        }

        /// <summary>Owner: hold the given gun (automated screenshots).</summary>
        public void Hold(int tier)
        {
            if (IsOwner) Tier.Value = (byte)Mathf.Clamp(tier, 0, Tiers.Length - 1);
        }

        void ShowTier()
        {
            for (int i = 0; tierParts != null && i < tierParts.Length; i++)
                if (tierParts[i] != null) tierParts[i].SetActive(i == Tier.Value);
            for (int i = 0; tierParts3P != null && i < tierParts3P.Length; i++)
                if (tierParts3P[i] != null) tierParts3P[i].SetActive(i == Tier.Value);
            int t = Tier.Value;
            if (tierMuzzles != null && t < tierMuzzles.Length && tierMuzzles[t] != null)
            {
                muzzle = tierMuzzles[t];
                if (muzzleLight != null) muzzleLight.transform.SetParent(muzzle, false);
            }
            if (tierMuzzles3P != null && t < tierMuzzles3P.Length && tierMuzzles3P[t] != null) worldMuzzle = tierMuzzles3P[t];
        }

        // ------------------------------------------------------------ server: upgrades

        /// <summary>Server: unlock the machine gun (replaces the AK-47). False if it already was.</summary>
        public bool ServerUnlockHeavy()
        {
            if (!IsServer || Heavy.Value) return false;
            Heavy.Value = true;
            return true;
        }

        /// <summary>Server: add grenades (capped). Returns how many were added.</summary>
        public int ServerAddGrenades(int count)
        {
            if (!IsServer) return 0;
            int now = Mathf.Min(MaxGrenades, Grenades.Value + count);
            int added = now - Grenades.Value;
            Grenades.Value = (byte)now;
            return added;
        }

        /// <summary>Server (bot) or owner: throw a grenade from the eyes along `dir`.</summary>
        public bool TryThrowGrenade(Vector3 dir)
        {
            if (!life.IsAlive || Grenades.Value == 0 || Time.time < nextGrenade) return false;
            nextGrenade = Time.time + GrenadeCooldown;
            throwAnim = 1f;
            pc.PlayBuildAnim();
            Vector3 eye = pc.IsBot || pc.Cam == null ? pc.CameraRoot.position : pc.Cam.transform.position;
            if (IsServer) ServerThrow(eye, dir);
            else ThrowRpc(eye, dir);
            return true;
        }

        [Rpc(SendTo.Server)]
        void ThrowRpc(Vector3 eye, Vector3 dir) => ServerThrow(eye, dir);

        void ServerThrow(Vector3 eye, Vector3 dir)
        {
            if (Grenades.Value == 0 || !life.IsAlive) return;
            if ((eye - pc.CameraRoot.position).sqrMagnitude > 4f) eye = pc.CameraRoot.position; // stale client position
            Grenades.Value--;
            dir = dir.sqrMagnitude > 0.01f ? dir.normalized : transform.forward;
            Vector3 v = dir * 16f + Vector3.up * 4f;
            FxManager.Instance?.ServerLaunch(eye + dir * 0.6f, v, GrenadeDamage, GrenadeRadius, Team.Zombies, FxStyle.Shell,
                life.AttackerId, 3f);
        }

        void Update()
        {
            if (!IsOwner) return;
            if (pc.IsBot)
            {
                BotUpdate();
                return;
            }
            float dt = Time.deltaTime;
            kick = Mathf.MoveTowards(kick, 0f, dt * 8f);
            if (viewModel != null)
            {
                bool show = life.IsAlive && (build == null || !build.Active) && !Scoped;
                if (viewModel.gameObject.activeSelf != show) viewModel.gameObject.SetActive(show);
                float bob = pc.Velocity.magnitude > 0.5f ? Mathf.Sin(Time.time * (pc.Sprinting ? 14f : 9f)) * 0.012f : 0f;
                float reloadDip = reloading ? Mathf.Sin(ReloadProgress * Mathf.PI) * 0.18f : 0f;
                throwAnim = Mathf.MoveTowards(throwAnim, 0f, dt * 2.5f);
                reloadDip += Mathf.Sin(throwAnim * Mathf.PI) * 0.22f;
                // aiming: the gun comes to the middle of the screen; the scope hides it
                Vector3 aimShift = new Vector3(-vmRest.x, 0.04f, 0.02f) * aimBlend;
                viewModel.localPosition = vmRest + aimShift + new Vector3(0f, bob * (1f - aimBlend * 0.8f) - reloadDip, -0.06f * kick);
                viewModel.localRotation = vmRestRot * Quaternion.Euler(-6f * kick + 35f * reloadDip, 0f, 0f);
            }
            if (muzzleLight != null && muzzleLight.enabled && Time.time > nextShot - 1f / Stats.fireRate + 0.04f) muzzleLight.enabled = false;

            if (!life.IsAlive) return;
            if (reloading && Time.time >= reloadDone)
            {
                reloading = false;
                ammo = Magazine;
            }
            bool building = build != null && build.Active;
            Aiming = !building && !reloading && (HallowInput.Held(HallowInput.Aim) || ForceAim);
            UpdateZoom(dt);
            if (building) return;
            if (HallowInput.Pressed(HallowInput.Swap)) NextWeapon();
            if (HallowInput.Pressed(HallowInput.Reload) && ammo < Magazine && !reloading) StartReload();
            if (HallowInput.Pressed(HallowInput.Grenade))
            {
                if (Grenades.Value == 0) GameManager.Instance?.LocalToast("Granata yo'q. Archa sovg'alari va qurol xonasidan oling.");
                else TryThrowGrenade(pc.Cam.transform.forward);
            }

            bool trigger = HallowInput.Held(HallowInput.Fire) || (AutoFire && ZombieInSights());
            if (trigger && !reloading && Time.time >= nextShot)
            {
                if (ammo > 0) Fire();
                else StartReload();
            }
        }

        void UpdateZoom(float dt)
        {
            var cam = pc.Cam;
            if (cam == null) return;
            if (baseFov < 0f) baseFov = cam.fieldOfView;
            aimBlend = Mathf.MoveTowards(aimBlend, Aiming && life.IsAlive ? 1f : 0f, dt * (Stats.scope ? 5f : 7f));
            float t = aimBlend * aimBlend * (3f - 2f * aimBlend);
            cam.fieldOfView = Mathf.Lerp(baseFov, Stats.aimFov, t);
        }

        /// <summary>Reload now if the magazine is not full (used by AutoPilot).</summary>
        public void RequestReload()
        {
            if (ammo < Magazine && !reloading && life.IsAlive) StartReload();
        }

        void StartReload()
        {
            reloading = true;
            Aiming = false;
            reloadDone = Time.time + Stats.reload;
        }

        static readonly RaycastHit[] Hits = new RaycastHit[24];

        /// <summary>Hits along the ray, nearest first, until a wall or the gun's pierce count of zombies.</summary>
        static int Trace(Vector3 origin, Vector3 dir, in TierStats st, Action<RaycastHit, Health> zombieHit, out Vector3 end, out bool hitSomething,
            out ImpactKind lastKind)
        {
            int n = Physics.RaycastNonAlloc(origin, dir, Hits, st.range, Layers.ShotMask, QueryTriggerInteraction.Ignore);
            Array.Sort(Hits, 0, n, HitComparer);
            int zombies = 0;
            end = origin + dir * st.range;
            hitSomething = false;
            lastKind = ImpactKind.Dust;
            Health lastZ = null;
            for (int i = 0; i < n; i++)
            {
                var hit = Hits[i];
                var h = Health.Of(hit.collider);
                if (h != null && h.Team == Team.Zombies && !h.IsDead)
                {
                    if (h == lastZ) continue; // several colliders of one zombie
                    lastZ = h;
                    zombieHit(hit, h);
                    end = hit.point;
                    hitSomething = true;
                    lastKind = ImpactKind.Blood;
                    if (++zombies >= Mathf.Max(1, st.pierce)) return zombies;
                    continue;
                }
                if (h != null && h.Team == Team.Zombies) continue; // dead body
                end = hit.point;
                hitSomething = true;
                lastKind = h != null && h.GetComponent<Structure>() != null ? ImpactKind.Sparks : ImpactKind.Dust;
                return zombies;
            }
            return zombies;
        }

        static readonly System.Collections.Generic.IComparer<RaycastHit> HitComparer =
            System.Collections.Generic.Comparer<RaycastHit>.Create((a, b) => a.distance.CompareTo(b.distance));

        void Fire()
        {
            nextShot = Time.time + 1f / Stats.fireRate;
            ammo--;
            kick = 1f;
            if (muzzleLight != null) muzzleLight.enabled = true;

            Camera cam = pc.Cam;
            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            var st = Stats;
            float s = st.spread + (pc.Velocity.magnitude > 0.5f ? moveSpread : 0f);
            if (Aiming) s = st.scope ? 0f : s * 0.45f;
            Vector3 dir = (ray.direction + UnityEngine.Random.insideUnitSphere * s).normalized;
            Vector3 from = muzzle != null && !Scoped ? muzzle.position : ray.origin + ray.direction * 0.5f;
            bool anyHead = false, anyZombie = false;
            Trace(ray.origin, dir, st, (hit, h) =>
            {
                bool head = hit.point.y > hit.collider.bounds.max.y - 0.32f;
                HitRpc(h.NetworkObject, st.damage * (head ? headMultiplier : 1f));
                anyHead |= head;
                anyZombie = true;
            }, out var end, out bool solid, out var kind);
            if (anyZombie) LocalHit?.Invoke(anyHead);
            FxManager.Instance?.Shot(from, end, FxStyle.Bullet, kind, solid);
        }

        [Rpc(SendTo.Server)]
        void HitRpc(NetworkObjectReference target, float amount, RpcParams rpc = default)
        {
            if (!target.TryGet(out var no)) return;
            var h = no.GetComponent<Health>();
            if (h == null || h.Team != Team.Zombies) return;
            // the gun in the hands may have just changed (owner-written): clamp to the strongest gun
            h.ServerDamage(Mathf.Min(amount, Tiers[Sniper].damage * headMultiplier), rpc.Receive.SenderClientId);
        }

        void BotUpdate()
        {
            if (!life.IsAlive)
            {
                reloading = false;
                ammo = Magazine;
                return;
            }
            if (reloading && Time.time >= reloadDone)
            {
                reloading = false;
                ammo = Magazine;
            }
            if (!BotTrigger || reloading || Time.time < nextShot) return;
            if (ammo <= 0)
            {
                StartReload();
                return;
            }
            nextShot = Time.time + 1f / Stats.fireRate;
            ammo--;
            Transform eye = pc.CameraRoot;
            float s = botSpread + (pc.Velocity.magnitude > 0.5f ? moveSpread : 0f);
            Vector3 dir = (eye.forward + UnityEngine.Random.insideUnitSphere * s).normalized;
            Vector3 from = worldMuzzle != null && worldMuzzle.gameObject.activeInHierarchy ? worldMuzzle.position : eye.position;
            var st = Stats;
            Trace(eye.position, dir, st, (hit, h) =>
            {
                bool head = hit.point.y > hit.collider.bounds.max.y - 0.32f;
                h.ServerDamage(st.damage * (head ? headMultiplier : 1f), PlayerLife.BotAttackerId);
                BotHits++;
            }, out var end, out bool solid, out var kind);
            FxManager.Instance?.Shot(from, end, FxStyle.Bullet, kind, solid);
        }

        bool ZombieInSights()
        {
            Ray ray = pc.Cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            if (!Physics.Raycast(ray, out var hit, 60f, Layers.ShotMask, QueryTriggerInteraction.Ignore)) return false;
            var h = Health.Of(hit.collider);
            return h != null && h.Team == Team.Zombies && !h.IsDead;
        }
    }
}
