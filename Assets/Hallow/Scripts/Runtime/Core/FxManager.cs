using System.Collections.Generic;
using Hallow.Combat;
using Unity.Netcode;
using UnityEngine;

namespace Hallow.Core
{
    public enum FxStyle : byte { Bullet, Turret, Spit, Shell }

    public enum ImpactKind : byte { Dust, Blood, Acid, Explosion, Sparks }

    /// <summary>Lightweight effects (tracers, sparks, blood, explosions) shown on every peer,
    /// plus the server-side ballistic projectiles (spitter acid, cannon shells).</summary>
    public class FxManager : NetworkBehaviour
    {
        public static FxManager Instance { get; private set; }

        [SerializeField] Material tracerMaterial;
        [SerializeField] Material turretTracerMaterial;
        [SerializeField] Material bloodMaterial;
        [SerializeField] Material dustMaterial;
        [SerializeField] Material acidMaterial;
        [SerializeField] Material fireMaterial;

        struct Tracer
        {
            public LineRenderer line;
            public float until;
        }

        struct Bit
        {
            public Transform t;
            public Vector3 v;
            public float life, maxLife, size;
            public bool gravity;
        }

        struct VisualShot
        {
            public Transform t;
            public Vector3 p, v;
            public float until;
            public FxStyle style;
        }

        struct ServerShot
        {
            public Vector3 p, v;
            public float until;
            public float damage, splash;
            public Team hits;
            public ulong owner;
            public FxStyle style;
        }

        readonly List<Tracer> tracers = new();
        readonly Stack<LineRenderer> freeLines = new();
        readonly List<Bit> bits = new();
        readonly Stack<Transform> freeBits = new();
        readonly List<VisualShot> visualShots = new();
        readonly List<ServerShot> serverShots = new();
        readonly Collider[] overlap = new Collider[32];
        Mesh sphereMesh;

        void Awake()
        {
            Instance = this;
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphereMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(tmp);
        }

        public override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        // ------------------------------------------------------------ public API

        /// <summary>Draw a tracer here and on every other peer.</summary>
        public void Shot(Vector3 from, Vector3 to, FxStyle style, ImpactKind impact, bool hit)
        {
            PlayShot(from, to, style, impact, hit);
            if (IsSpawned) ShotRpc(from, to, (byte)style, (byte)impact, hit);
        }

        [Rpc(SendTo.NotMe)]
        void ShotRpc(Vector3 from, Vector3 to, byte style, byte impact, bool hit)
        {
            PlayShot(from, to, (FxStyle)style, (ImpactKind)impact, hit);
        }

        public void Impact(Vector3 p, Vector3 n, ImpactKind kind)
        {
            PlayImpact(p, n, kind);
            if (IsSpawned) ImpactRpc(p, n, (byte)kind);
        }

        [Rpc(SendTo.NotMe)]
        void ImpactRpc(Vector3 p, Vector3 n, byte kind) => PlayImpact(p, n, (ImpactKind)kind);

        /// <summary>Server: launch a ballistic projectile that damages `hits` on impact.</summary>
        public void ServerLaunch(Vector3 from, Vector3 velocity, float damage, float splash, Team hits, FxStyle style,
            ulong owner = Health.NoAttacker, float maxSeconds = 4f)
        {
            if (!IsServer) return;
            serverShots.Add(new ServerShot
            {
                p = from, v = velocity, until = Time.time + maxSeconds, damage = damage, splash = splash,
                hits = hits, owner = owner, style = style,
            });
            LaunchVisualRpc(from, velocity, (byte)style, maxSeconds);
        }

        [Rpc(SendTo.Everyone)]
        void LaunchVisualRpc(Vector3 from, Vector3 velocity, byte style, float maxSeconds)
        {
            var t = GetBit(style == (byte)FxStyle.Spit ? acidMaterial : fireMaterial);
            t.localScale = Vector3.one * (style == (byte)FxStyle.Spit ? 0.3f : 0.25f);
            t.position = from;
            visualShots.Add(new VisualShot { t = t, p = from, v = velocity, until = Time.time + maxSeconds, style = (FxStyle)style });
        }

        /// <summary>Server: damage everything of a team inside a radius (boss slam, shells, acid).</summary>
        public int ServerSplash(Vector3 p, float radius, float damage, Team hits, ulong owner = Health.NoAttacker,
            Health exclude = null)
        {
            if (!IsServer) return 0;
            int mask = hits == Team.Zombies
                ? Layers.Mask(Layers.Zombie)
                : Layers.Mask(Layers.Player, Layers.Structure, Layers.Building);
            int n = Physics.OverlapSphereNonAlloc(p, radius, overlap, mask, QueryTriggerInteraction.Ignore);
            var done = new HashSet<Health>();
            int count = 0;
            for (int i = 0; i < n; i++)
            {
                var h = Health.Of(overlap[i]);
                if (h == null || h == exclude || h.Team != hits || !done.Add(h)) continue;
                // falloff: full damage at the centre, half at the edge
                float d = Vector3.Distance(p, overlap[i].ClosestPoint(p));
                float k = Mathf.Lerp(1f, 0.5f, Mathf.Clamp01(d / Mathf.Max(radius, 0.01f)));
                if (h.ServerDamage(damage * k, owner)) count++;
            }
            return count;
        }

        // ------------------------------------------------------------ update

        void Update()
        {
            float now = Time.time;
            float dt = Time.deltaTime;

            for (int i = tracers.Count - 1; i >= 0; i--)
            {
                if (now < tracers[i].until) continue;
                tracers[i].line.enabled = false;
                freeLines.Push(tracers[i].line);
                tracers.RemoveAt(i);
            }

            for (int i = bits.Count - 1; i >= 0; i--)
            {
                var b = bits[i];
                b.life -= dt;
                if (b.life <= 0f)
                {
                    ReleaseBit(b.t);
                    bits.RemoveAt(i);
                    continue;
                }
                if (b.gravity) b.v += Physics.gravity * dt;
                b.t.position += b.v * dt;
                b.t.localScale = Vector3.one * (b.size * Mathf.Clamp01(b.life / b.maxLife));
                bits[i] = b;
            }

            for (int i = visualShots.Count - 1; i >= 0; i--)
            {
                var s = visualShots[i];
                s.v += Physics.gravity * dt;
                Vector3 next = s.p + s.v * dt;
                bool landed = Physics.Linecast(s.p, next, out var hit, Layers.GroundMask | Layers.Mask(Layers.Building),
                    QueryTriggerInteraction.Ignore);
                if (landed || now > s.until)
                {
                    PlayImpact(landed ? hit.point : next, landed ? hit.normal : Vector3.up,
                        s.style == FxStyle.Spit ? ImpactKind.Acid : ImpactKind.Explosion);
                    ReleaseBit(s.t);
                    visualShots.RemoveAt(i);
                    continue;
                }
                s.p = next;
                s.t.position = next;
                visualShots[i] = s;
            }

            if (IsServer) StepServerShots(dt, now);
        }

        void StepServerShots(float dt, float now)
        {
            int victimMask = Layers.Mask(Layers.Player, Layers.Structure, Layers.Building, Layers.Zombie);
            int stopMask = Layers.GroundMask | victimMask;
            for (int i = serverShots.Count - 1; i >= 0; i--)
            {
                var s = serverShots[i];
                s.v += Physics.gravity * dt;
                Vector3 next = s.p + s.v * dt;
                bool hitSomething = Physics.SphereCast(s.p, 0.25f, (next - s.p).normalized, out var hit,
                    (next - s.p).magnitude, stopMask, QueryTriggerInteraction.Ignore);
                if (hitSomething)
                {
                    var h = Health.Of(hit.collider);
                    // shells fly through defenders, acid flies through zombies
                    if (h != null && h.Team != s.hits)
                    {
                        s.p = next;
                        serverShots[i] = s;
                        continue;
                    }
                }
                if (hitSomething || now > s.until)
                {
                    Vector3 at = hitSomething ? hit.point : next;
                    ServerSplash(at, s.splash, s.damage, s.hits, s.owner);
                    serverShots.RemoveAt(i);
                    continue;
                }
                s.p = next;
                serverShots[i] = s;
            }
        }

        // ------------------------------------------------------------ visuals

        void PlayShot(Vector3 from, Vector3 to, FxStyle style, ImpactKind impact, bool hit)
        {
            var line = freeLines.Count > 0 ? freeLines.Pop() : NewLine();
            line.sharedMaterial = style == FxStyle.Turret ? turretTracerMaterial : tracerMaterial;
            float w = style == FxStyle.Turret ? 0.05f : 0.03f;
            line.startWidth = w;
            line.endWidth = w * 0.4f;
            line.SetPosition(0, from);
            line.SetPosition(1, to);
            line.enabled = true;
            tracers.Add(new Tracer { line = line, until = Time.time + 0.05f });
            if (hit) PlayImpact(to, (from - to).normalized, impact);
        }

        void PlayImpact(Vector3 p, Vector3 n, ImpactKind kind)
        {
            Material m = kind switch
            {
                ImpactKind.Blood => bloodMaterial,
                ImpactKind.Acid => acidMaterial,
                ImpactKind.Explosion => fireMaterial,
                ImpactKind.Sparks => turretTracerMaterial,
                _ => dustMaterial,
            };
            int count = kind == ImpactKind.Explosion ? 22 : kind == ImpactKind.Acid ? 14 : 7;
            float speed = kind == ImpactKind.Explosion ? 7f : 3f;
            float size = kind == ImpactKind.Explosion ? 0.45f : 0.09f;
            for (int i = 0; i < count; i++)
            {
                var t = GetBit(m);
                Vector3 dir = (n + Random.insideUnitSphere * 0.9f).normalized;
                t.position = p + n * 0.05f;
                float life = Random.Range(0.25f, kind == ImpactKind.Explosion ? 0.9f : 0.5f);
                bits.Add(new Bit
                {
                    t = t, v = dir * speed * Random.Range(0.4f, 1f), life = life, maxLife = life,
                    size = size * Random.Range(0.6f, 1.3f), gravity = kind != ImpactKind.Explosion,
                });
            }
        }

        LineRenderer NewLine()
        {
            var go = new GameObject("Tracer");
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.useWorldSpace = true;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        Transform GetBit(Material m)
        {
            Transform t;
            if (freeBits.Count > 0)
            {
                t = freeBits.Pop();
                t.gameObject.SetActive(true);
            }
            else
            {
                var go = new GameObject("FxBit");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = sphereMesh;
                var r = go.AddComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                t = go.transform;
            }
            t.GetComponent<MeshRenderer>().sharedMaterial = m;
            return t;
        }

        void ReleaseBit(Transform t)
        {
            t.gameObject.SetActive(false);
            freeBits.Push(t);
        }
    }
}
