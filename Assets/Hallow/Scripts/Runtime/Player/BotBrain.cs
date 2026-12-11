using Hallow.Core;
using Hallow.Enemies;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace Hallow.Player
{
    /// <summary>AI teammate (server only). When one person plays, GameManager spawns the PlayerBot
    /// prefab: the same body, health and rifle as a player, steered by this brain.
    /// Between waves it stays near the human; in combat it picks the most dangerous zombie,
    /// walks the NavMesh until it has a clear shot, turns towards it at human speed and fires.</summary>
    [RequireComponent(typeof(PlayerController), typeof(PlayerWeapon), typeof(PlayerLife))]
    public class BotBrain : NetworkBehaviour
    {
        [SerializeField] float engageRange = 36f;
        [SerializeField] float keepMin = 6.5f;
        [SerializeField] float keepMax = 15f;
        [SerializeField] float turnSpeed = 200f;
        [SerializeField] float reactionSeconds = 0.35f;
        [SerializeField] float aimTolerance = 3.5f;
        [SerializeField] float followDistance = 6f;

        static readonly int SightMask = Layers.Mask(Layers.Environment, Layers.Building);

        PlayerController pc;
        PlayerWeapon weapon;
        PlayerLife life;
        NavMeshPath path; // created in Awake: Unity refuses it in a field initializer
        Vector3 pathGoal = new(float.MaxValue, 0f, 0f);
        float nextPath, nextThink, seenSince = -1f, nextStrafeFlip;
        float strafeSign = 1f;
        Vector3 lastPos;
        float stuckFor;
        ZombieAI target;

        void Awake()
        {
            pc = GetComponent<PlayerController>();
            weapon = GetComponent<PlayerWeapon>();
            life = GetComponent<PlayerLife>();
            path = new NavMeshPath();
        }

        void Update()
        {
            if (!IsServer || !IsSpawned || !life.IsBot) return;
            var gm = GameManager.Instance;
            bool active = gm != null && gm.IsPlaying && life.IsAlive;
            if (!active)
            {
                Idle();
                return;
            }

            if (Time.time >= nextThink)
            {
                nextThink = Time.time + 0.3f;
                target = gm.State.Value == GameState.Combat ? PickTarget() : null;
            }

            Vector3 me = transform.position;
            Vector3 move = Vector3.zero;
            bool sprint = false, fire = false;

            if (target != null && target.IsAlive)
            {
                Vector3 aim = AimPoint(target);
                float dist = Flat(target.transform.position - me).magnitude;
                bool seen = dist <= engageRange && Visible(aim);
                if (seen)
                {
                    if (seenSince < 0f) seenSince = Time.time;
                    pc.AimTowards(aim, turnSpeed);
                    float err = Vector3.Angle(pc.CameraRoot.forward, aim - pc.CameraRoot.position);
                    fire = Time.time - seenSince >= reactionSeconds && err <= aimTolerance;
                    if (dist < keepMin) move = Flat(me - target.transform.position).normalized; // too close: back off
                    else if (dist > keepMax) move = PathDirection(target.transform.position);
                    else move = Strafe(target.transform.position);
                }
                else
                {
                    seenSince = -1f;
                    move = PathDirection(target.transform.position);
                    sprint = dist > 18f;
                    LookAlong(move);
                }
            }
            else
            {
                seenSince = -1f;
                Vector3 guard = GuardPoint(gm);
                if (Flat(guard - me).magnitude > 2.5f)
                {
                    move = PathDirection(guard);
                    sprint = Flat(guard - me).magnitude > 14f;
                    LookAlong(move);
                }
                if (weapon.Ammo < weapon.Magazine) weapon.RequestReload();
            }

            // out of a fight with a light magazine: reload now rather than mid-fight
            if (!fire && seenSince < 0f && weapon.Ammo < weapon.Magazine / 3) weapon.RequestReload();
            weapon.BotTrigger = fire;
            move = Unstick(move);
            pc.SetAiInput(new Vector2(Vector3.Dot(move, transform.right), Vector3.Dot(move, transform.forward)), sprint);
        }

        void Idle()
        {
            weapon.BotTrigger = false;
            pc.SetAiInput(Vector2.zero, false);
            seenSince = -1f;
            target = null;
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }

        static Vector3 AimPoint(ZombieAI z)
        {
            var col = z.GetComponent<Collider>();
            if (col != null && col.enabled)
            {
                var b = col.bounds;
                return new Vector3(b.center.x, Mathf.Lerp(b.min.y, b.max.y, 0.72f), b.center.z);
            }
            return z.transform.position + Vector3.up * 1.3f;
        }

        bool Visible(Vector3 point) =>
            !Physics.Linecast(pc.CameraRoot.position, point, SightMask, QueryTriggerInteraction.Ignore);

        /// <summary>Closest threat first; zombies hitting the building or a player count as closer.</summary>
        ZombieAI PickTarget()
        {
            Vector3 me = transform.position;
            var building = CampusBuilding.Instance;
            ZombieAI best = null;
            float bestScore = float.MaxValue;
            foreach (var z in ZombieAI.Active)
            {
                if (z == null || !z.IsAlive) continue;
                Vector3 zp = z.transform.position;
                float score = Flat(zp - me).magnitude;
                if (building != null && building.DistanceTo(zp) < 6f) score *= 0.6f;
                foreach (var p in PlayerLife.All)
                    if (p != null && p != life && p.IsAlive && Flat(p.transform.position - zp).magnitude < 6f)
                        score *= 0.6f;
                if (z == target) score *= 0.8f; // keep the current target unless something is much closer
                if (score < bestScore)
                {
                    bestScore = score;
                    best = z;
                }
            }
            return best;
        }

        /// <summary>Near the human teammate (a little behind and to the side), or the second spawn.</summary>
        Vector3 GuardPoint(GameManager gm)
        {
            foreach (var p in PlayerLife.All)
            {
                if (p == null || p.IsBot || !p.IsAlive) continue;
                Vector3 side = p.transform.right * (followDistance * 0.7f) - p.transform.forward * (followDistance * 0.5f);
                return p.transform.position + side;
            }
            return gm.SpawnPointFor(life).position;
        }

        Vector3 PathDirection(Vector3 goal)
        {
            Vector3 me = transform.position;
            if (Time.time >= nextPath || Flat(goal - pathGoal).sqrMagnitude > 4f)
            {
                nextPath = Time.time + 0.5f;
                pathGoal = goal;
                if (NavMesh.SamplePosition(me, out var a, 3f, NavMesh.AllAreas) &&
                    NavMesh.SamplePosition(goal, out var b, 4f, NavMesh.AllAreas))
                    NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, path);
                else path.ClearCorners();
            }
            var corners = path.corners;
            for (int i = 0; i < corners.Length; i++)
            {
                Vector3 c = Flat(corners[i] - me);
                if (c.sqrMagnitude < 1.2f * 1.2f) continue;
                return c.normalized;
            }
            return Flat(goal - me).normalized;
        }

        /// <summary>Side-step around the target while shooting; turn back at walls and the NavMesh edge.</summary>
        Vector3 Strafe(Vector3 around)
        {
            if (Time.time >= nextStrafeFlip)
            {
                nextStrafeFlip = Time.time + Random.Range(1.2f, 2.8f);
                strafeSign = Random.value < 0.5f ? -1f : 1f;
            }
            Vector3 to = Flat(around - transform.position).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, to) * strafeSign;
            Vector3 probe = transform.position + side * 1.5f;
            if (!NavMesh.SamplePosition(probe, out _, 0.6f, NavMesh.AllAreas))
            {
                strafeSign = -strafeSign;
                side = -side;
            }
            return side * 0.6f;
        }

        void LookAlong(Vector3 move)
        {
            if (move.sqrMagnitude < 0.01f) return;
            pc.AimTowards(pc.CameraRoot.position + move * 10f, turnSpeed * 0.7f);
        }

        /// <summary>Walking but not moving for a while: try another direction for a moment.</summary>
        Vector3 Unstick(Vector3 move)
        {
            Vector3 p = transform.position;
            bool tryingToMove = move.sqrMagnitude > 0.1f;
            stuckFor = tryingToMove && Flat(p - lastPos).magnitude < 0.6f * Time.deltaTime ? stuckFor + Time.deltaTime : 0f;
            lastPos = p;
            if (stuckFor < 0.8f) return move;
            nextPath = 0f;
            if (stuckFor > 1.6f) stuckFor = 0f;
            return Quaternion.Euler(0f, 90f * strafeSign, 0f) * move;
        }
    }
}
