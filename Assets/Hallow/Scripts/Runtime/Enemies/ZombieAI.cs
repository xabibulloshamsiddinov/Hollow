using System.Collections;
using System.Collections.Generic;
using Hallow.Building;
using Hallow.Combat;
using Hallow.Core;
using Hallow.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace Hallow.Enemies
{
    /// <summary>Server-side zombie brain. Priority: nearby player, nearby turret or
    /// barricade, otherwise the generator inside the university. A zombie outside goes to the
    /// nearest door or window (<see cref="Breach"/>): boarded up, it smashes it; broken, it walks in.
    /// From outside only spitters bother with players up on balconies.
    /// Walkers/tanks melee, the spitter throws acid from range, the boss roars and slams the ground.</summary>
    [RequireComponent(typeof(NavMeshAgent), typeof(Health), typeof(ZombieAnimSync))]
    public class ZombieAI : NetworkBehaviour
    {
        public static readonly List<ZombieAI> Active = new();

        [SerializeField] ZombieDefinition def;

        enum Mode { Move, Attack, Special, Dead }

        NavMeshAgent agent;
        Health health;
        ZombieAnimSync anim;

        Mode mode;
        float modeStart, modeEnd, eventTime;
        bool eventDone;
        float nextAttack, nextSpecial, nextRetarget, nextPath;
        Vector3 lastDestination;

        TargetType targetType;
        Health targetHealth;
        Transform targetTransform;
        Collider targetCollider;
        int slot = -1;
        Breach breach;
        int salt;
        ulong grudgeClient = Health.NoAttacker;
        float grudgeUntil;

        static readonly List<TargetSelector.Candidate> PlayerCands = new();
        static readonly List<PlayerLife> PlayerRefs = new();
        static readonly List<TargetSelector.Candidate> StructCands = new();
        static readonly List<Structure> StructRefs = new();

        public ZombieDefinition Def => def;
        public bool IsAlive => mode != Mode.Dead && health != null && !health.IsDead;

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            health = GetComponent<Health>();
            anim = GetComponent<ZombieAnimSync>();
            agent.enabled = false;
        }

        public override void OnNetworkSpawn()
        {
            Active.Add(this);
            if (!IsServer) return;
            health.SetMax(def.maxHp);
            health.ServerDamaged += OnDamaged;
            health.ServerDied += OnDied;
            anim.Dead.Value = false;
            agent.enabled = true;
            agent.Warp(transform.position);
            agent.speed = def.moveSpeed * Random.Range(0.9f, 1.1f);
            agent.isStopped = false;
            mode = Mode.Move;
            nextRetarget = 0f;
            nextAttack = Time.time + 0.5f;
            nextSpecial = Time.time + Random.Range(1f, 3f);
            grudgeClient = Health.NoAttacker;
            salt = Random.Range(0, 1 << 12);
            if (def.kind == ZombieKind.Boss) StartSpecial(ZombieAction.Roar, 1.5f, -1f);
        }

        public override void OnNetworkDespawn()
        {
            Active.Remove(this);
            if (!IsServer) return;
            health.ServerDamaged -= OnDamaged;
            health.ServerDied -= OnDied;
            ReleaseSlot();
            ReleaseBreach();
            agent.enabled = false;
        }

        // ------------------------------------------------------------ update

        void Update()
        {
            if (!IsServer || !IsSpawned || mode == Mode.Dead) return;
            var gm = GameManager.Instance;
            if (gm != null && gm.State.Value == GameState.Defeat)
            {
                if (agent.isOnNavMesh) agent.isStopped = true;
                return;
            }

            if (mode == Mode.Attack || mode == Mode.Special)
            {
                FaceTarget();
                if (!eventDone && Time.time >= eventTime && eventTime >= 0f)
                {
                    eventDone = true;
                    if (mode == Mode.Attack) ApplyMelee();
                    else ApplySpecial();
                }
                if (Time.time >= modeEnd)
                {
                    mode = Mode.Move;
                    if (agent.isOnNavMesh) agent.isStopped = false;
                }
                return;
            }

            if (Time.time >= nextRetarget || !TargetValid())
            {
                nextRetarget = Time.time + 0.4f;
                ChooseTarget();
            }
            if (targetType == TargetType.None) return;

            Vector3 aim = TargetPoint();
            float dist = DistanceToTarget(aim);

            // boss: slam when someone (or something) is close
            if (def.kind == ZombieKind.Boss && Time.time >= nextSpecial && SomethingWithin(def.slamRadius))
            {
                StartSpecial(ZombieAction.Special, def.specialClipSeconds, def.specialEventTime);
                nextSpecial = Time.time + def.slamCooldown;
                return;
            }

            // spitter: throw acid from range when it can see the target
            if (def.ranged && Time.time >= nextSpecial && dist <= def.preferredRange && HasLineOfSight(aim))
            {
                StartSpecial(ZombieAction.Special, def.specialClipSeconds, def.specialEventTime);
                nextSpecial = Time.time + def.attackCooldown;
                return;
            }

            if (!def.ranged && dist <= def.attackRange && Time.time >= nextAttack)
            {
                StartAttack();
                return;
            }

            // keep walking
            float stop = def.ranged ? def.preferredRange * 0.75f : def.attackRange * 0.6f;
            agent.stoppingDistance = targetType == TargetType.Building || targetType == TargetType.Breach ? 0.3f : stop;
            Vector3 dest = targetType switch
            {
                TargetType.Building => CampusBuilding.Instance.SlotPosition(slot, transform.position),
                TargetType.Breach when breach != null => breach.ApproachPoint(salt),
                _ => aim,
            };
            if (Time.time >= nextPath || (dest - lastDestination).sqrMagnitude > 1f)
            {
                nextPath = Time.time + 0.5f;
                lastDestination = dest;
                if (agent.isOnNavMesh) agent.SetDestination(dest);
            }
            if (def.ranged && dist <= def.preferredRange * 0.8f && agent.isOnNavMesh) agent.isStopped = true;
            else if (agent.isOnNavMesh) agent.isStopped = false;
        }

        // ------------------------------------------------------------ targets

        void ChooseTarget()
        {
            var building = CampusBuilding.Instance;
            bool inside = building != null && building.IsInside(transform.position);
            float myY = transform.position.y;
            // From outside a melee zombie can only reach what is outside on its own level (the building is
            // sealed by its doors and windows); a spitter also takes anything it can see through a window.
            bool Reachable(Vector3 p)
            {
                if (inside) return true;
                bool behindWalls = building != null && building.IsInside(p);
                if (def.ranged) return !behindWalls || HasLineOfSight(p + Vector3.up * 0.8f);
                return !behindWalls && Mathf.Abs(p.y - myY) < 2.5f;
            }
            PlayerCands.Clear();
            PlayerRefs.Clear();
            foreach (var p in PlayerLife.All)
            {
                if (p == null) continue;
                bool alive = p.IsAlive && Reachable(p.transform.position);
                // a player that shot us is chased from further away for a few seconds
                if (alive && p.AttackerId == grudgeClient && Time.time < grudgeUntil)
                {
                    SetTarget(TargetType.Player, p.Health, p.transform, p.GetComponent<Collider>());
                    return;
                }
                PlayerCands.Add(new TargetSelector.Candidate(p.transform.position, alive));
                PlayerRefs.Add(p);
            }
            StructCands.Clear();
            StructRefs.Clear();
            foreach (var s in Structure.Active)
            {
                if (s == null) continue;
                StructCands.Add(new TargetSelector.Candidate(s.transform.position, !s.Health.IsDead && Reachable(s.transform.position)));
                StructRefs.Add(s);
            }
            bool standing = building != null && !building.Health.IsDead;
            var type = TargetSelector.Choose(transform.position, PlayerCands, StructCands,
                def.ranged ? def.preferredRange : def.aggroRadius, def.structureRadius, standing, out int idx);
            switch (type)
            {
                case TargetType.Player:
                    SetTarget(type, PlayerRefs[idx].Health, PlayerRefs[idx].transform, PlayerRefs[idx].GetComponent<Collider>());
                    break;
                case TargetType.Structure:
                    SetTarget(type, StructRefs[idx].Health, StructRefs[idx].transform, StructRefs[idx].GetComponent<Collider>());
                    break;
                case TargetType.Building:
                {
                    var b = inside ? null : PickBreach();
                    if (b != null && !b.IsOpen)
                    {
                        if (breach != b)
                        {
                            ReleaseBreach();
                            breach = b;
                            b.Claims++;
                        }
                        SetTarget(TargetType.Breach, b.Health, b.transform, b.Barrier);
                        break;
                    }
                    if (targetType != TargetType.Building || slot < 0) slot = building.ClaimSlot(transform.position);
                    SetTarget(type, building.Health, building.transform, building.Footprint);
                    break;
                }
                default:
                    SetTarget(TargetType.None, null, null, null);
                    break;
            }
        }

        /// <summary>Nearest door / window, spread by how many zombies already work on it; broken ones are
        /// a little more attractive (the way in is open).</summary>
        Breach PickBreach()
        {
            Breach best = null;
            float bestScore = float.MaxValue;
            Vector3 me = transform.position;
            foreach (var b in Breach.Active)
            {
                if (b == null) continue;
                Vector3 d = b.transform.position - me;
                d.y = 0f;
                int claims = b.Claims - (b == breach ? 1 : 0);
                float score = d.magnitude + claims * 3.5f - (b.IsOpen ? 8f : 0f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = b;
                }
            }
            return best;
        }

        void ReleaseBreach()
        {
            if (breach != null && breach.Claims > 0) breach.Claims--;
            breach = null;
        }

        void SetTarget(TargetType type, Health h, Transform t, Collider c)
        {
            if (type != TargetType.Building) ReleaseSlot();
            if (type != TargetType.Breach) ReleaseBreach();
            targetType = type;
            targetHealth = h;
            targetTransform = t;
            targetCollider = c;
        }

        void ReleaseSlot()
        {
            if (slot >= 0 && CampusBuilding.Instance != null) CampusBuilding.Instance.ReleaseSlot(slot);
            slot = -1;
        }

        bool TargetValid() => targetType != TargetType.None && targetHealth != null && !targetHealth.IsDead
                              && targetTransform != null && targetTransform.gameObject.activeInHierarchy;

        Vector3 TargetPoint()
        {
            if (targetCollider != null && targetCollider.enabled) return targetCollider.ClosestPoint(transform.position + Vector3.up);
            return targetTransform != null ? targetTransform.position : transform.position;
        }

        float DistanceToTarget(Vector3 point)
        {
            Vector3 d = point - transform.position;
            d.y = 0f;
            return d.magnitude;
        }

        bool SomethingWithin(float radius)
        {
            foreach (var p in PlayerLife.All)
                if (p != null && p.IsAlive && (p.transform.position - transform.position).sqrMagnitude < radius * radius) return true;
            foreach (var s in Structure.Active)
                if (s != null && (s.transform.position - transform.position).sqrMagnitude < radius * radius) return true;
            var b = CampusBuilding.Instance;
            return b != null && b.DistanceTo(transform.position) < radius * 0.6f;
        }

        bool HasLineOfSight(Vector3 point)
        {
            Vector3 eye = transform.position + Vector3.up * 1.6f;
            Vector3 to = point + Vector3.up * 0.5f;
            return !Physics.Linecast(eye, to, Layers.Mask(Layers.Environment), QueryTriggerInteraction.Ignore);
        }

        void FaceTarget()
        {
            if (targetTransform == null) return;
            Vector3 d = TargetPoint() - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude < 0.01f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(d), 360f * Time.deltaTime);
        }

        // ------------------------------------------------------------ actions

        void StartAttack()
        {
            mode = Mode.Attack;
            modeStart = Time.time;
            modeEnd = Time.time + def.attackClipSeconds;
            eventTime = Time.time + def.attackHitTime * def.attackClipSeconds;
            eventDone = false;
            nextAttack = Time.time + def.attackClipSeconds + def.attackCooldown * Random.Range(0.8f, 1.2f);
            if (agent.isOnNavMesh) agent.isStopped = true;
            anim.ServerPlay(ZombieAction.Attack);
        }

        void StartSpecial(ZombieAction action, float seconds, float eventFraction)
        {
            mode = Mode.Special;
            modeStart = Time.time;
            modeEnd = Time.time + seconds;
            eventTime = eventFraction >= 0f ? Time.time + eventFraction * seconds : -1f;
            eventDone = false;
            if (agent.isOnNavMesh) agent.isStopped = true;
            anim.ServerPlay(action);
        }

        void ApplyMelee()
        {
            if (!TargetValid()) return;
            if (DistanceToTarget(TargetPoint()) > def.attackRange * 1.4f) return;
            targetHealth.ServerDamage(def.attackDamage);
        }

        void ApplySpecial()
        {
            var fx = FxManager.Instance;
            if (def.kind == ZombieKind.Boss)
            {
                Vector3 c = transform.position + transform.forward * 1.2f;
                if (fx != null)
                {
                    fx.Impact(c, Vector3.up, ImpactKind.Explosion);
                    fx.ServerSplash(c, def.slamRadius, def.slamDamage, Team.Defenders);
                }
                var b = CampusBuilding.Instance;
                if (b != null && b.DistanceTo(transform.position) < def.slamRadius) b.Health.ServerDamage(def.slamDamage);
                foreach (var br in Breach.Active)
                    if (br != null && !br.IsOpen && (br.transform.position - c).sqrMagnitude < def.slamRadius * def.slamRadius)
                        br.Health.ServerDamage(def.slamDamage * 2f);
                return;
            }
            if (def.ranged && TargetValid() && fx != null)
            {
                Vector3 from = transform.position + Vector3.up * 1.6f + transform.forward * 0.4f;
                Vector3 to = TargetPoint();
                if (targetType == TargetType.Player && targetTransform.TryGetComponent<CharacterController>(out var cc))
                    to = targetTransform.position + Vector3.up * 1.0f + cc.velocity * 0.4f;
                fx.ServerLaunch(from, Ballistic(from, to, def.projectileSpeed), def.attackDamage, def.projectileSplash,
                    Team.Defenders, FxStyle.Spit);
                // boards are not in the splash mask: acid eats them directly
                if (targetType == TargetType.Breach) targetHealth.ServerDamage(def.attackDamage);
            }
        }

        /// <summary>Launch velocity that lands on `to` with roughly `speed` horizontal speed.</summary>
        public static Vector3 Ballistic(Vector3 from, Vector3 to, float speed)
        {
            Vector3 d = to - from;
            Vector3 flat = new(d.x, 0f, d.z);
            float dist = flat.magnitude;
            float t = Mathf.Max(dist / Mathf.Max(speed, 0.1f), 0.2f);
            Vector3 v = flat / t;
            v.y = d.y / t - 0.5f * Physics.gravity.y * t;
            return v;
        }

        // ------------------------------------------------------------ damage

        void OnDamaged(float amount, ulong attacker)
        {
            if (mode == Mode.Dead) return;
            if (attacker != Health.NoAttacker)
            {
                grudgeClient = attacker;
                grudgeUntil = Time.time + 4f;
            }
            if (mode == Mode.Move && def.kind != ZombieKind.Boss && Random.value < 0.3f) anim.ServerPlay(ZombieAction.Hit);
        }

        void OnDied(ulong attacker)
        {
            mode = Mode.Dead;
            ReleaseSlot();
            if (agent.isOnNavMesh) agent.isStopped = true;
            agent.enabled = false;
            anim.Dead.Value = true;
            GameManager.Instance?.ServerOnZombieKilled(def);
            StartCoroutine(DespawnLater(def.deathClipSeconds + 3f));
        }

        IEnumerator DespawnLater(float seconds)
        {
            yield return new WaitForSeconds(seconds);
            if (IsSpawned) NetworkObject.Despawn(true);
        }
    }
}
