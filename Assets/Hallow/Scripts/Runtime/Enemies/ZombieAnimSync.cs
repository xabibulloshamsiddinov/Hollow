using Unity.Netcode;
using UnityEngine;

namespace Hallow.Enemies
{
    public enum ZombieAction : byte { Attack, Hit, Special, Roar }

    /// <summary>Drives the zombie Animator on every peer. Movement speed is measured
    /// locally from the (interpolated) transform; one-shot actions arrive by RPC.</summary>
    public class ZombieAnimSync : NetworkBehaviour
    {
        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int AnimSpeedId = Animator.StringToHash("AnimSpeed");
        static readonly int DeadId = Animator.StringToHash("Dead");
        static readonly int AttackId = Animator.StringToHash("Attack");
        static readonly int HitId = Animator.StringToHash("Hit");
        static readonly int SpecialId = Animator.StringToHash("Special");
        static readonly int RoarId = Animator.StringToHash("Roar");

        public readonly NetworkVariable<bool> Dead = new(false);

        [SerializeField] float walkGroundSpeed = 1f;

        Animator anim;
        Collider[] colliders;
        Vector3 lastPos;
        float speed;

        void Awake()
        {
            anim = GetComponentInChildren<Animator>();
            colliders = GetComponents<Collider>();
            var ai = GetComponent<ZombieAI>();
            if (ai != null && ai.Def != null) walkGroundSpeed = Mathf.Max(0.2f, ai.Def.walkGroundSpeed);
        }

        public override void OnNetworkSpawn()
        {
            lastPos = transform.position;
            speed = 0f;
            if (anim != null)
            {
                anim.Rebind();
                anim.Update(0f);
            }
            Dead.OnValueChanged += OnDead;
            OnDead(false, Dead.Value);
        }

        public override void OnNetworkDespawn()
        {
            Dead.OnValueChanged -= OnDead;
        }

        void OnDead(bool oldValue, bool dead)
        {
            foreach (var c in colliders) c.enabled = !dead;
            if (anim != null) anim.SetBool(DeadId, dead);
        }

        public void ServerPlay(ZombieAction action)
        {
            if (IsServer) PlayRpc((byte)action);
        }

        [Rpc(SendTo.Everyone)]
        void PlayRpc(byte action)
        {
            if (anim == null || Dead.Value) return;
            switch ((ZombieAction)action)
            {
                case ZombieAction.Attack: anim.SetTrigger(AttackId); break;
                case ZombieAction.Hit: anim.SetTrigger(HitId); break;
                case ZombieAction.Special: anim.SetTrigger(SpecialId); break;
                case ZombieAction.Roar: anim.SetTrigger(RoarId); break;
            }
        }

        void Update()
        {
            if (anim == null) return;
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            Vector3 p = transform.position;
            Vector3 d = p - lastPos;
            d.y = 0f;
            lastPos = p;
            speed = Mathf.Lerp(speed, d.magnitude / dt, 1f - Mathf.Exp(-10f * dt));
            anim.SetFloat(SpeedId, speed);
            anim.SetFloat(AnimSpeedId, Mathf.Clamp(speed / walkGroundSpeed, 0.4f, 3f));
        }
    }
}
