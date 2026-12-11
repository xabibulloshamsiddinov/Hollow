using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hallow.Player
{
    /// <summary>Third-person body: host = PlayerFemale, client = PlayerHarry.
    /// Drives the Animator from the synced movement, bends the spine with the aim,
    /// keeps the rifle between both hands. The owner only sees the body's shadow.</summary>
    public class PlayerVisual : NetworkBehaviour
    {
        static readonly int MoveXId = Animator.StringToHash("MoveX");
        static readonly int MoveYId = Animator.StringToHash("MoveY");
        static readonly int AnimSpeedId = Animator.StringToHash("AnimSpeed");
        static readonly int BuildId = Animator.StringToHash("Build");
        static readonly int DeadId = Animator.StringToHash("Dead");

        [SerializeField] GameObject hostModel;
        [SerializeField] GameObject clientModel;
        [SerializeField] Transform rifle;
        [Tooltip("Rifle-local position of the right wrist (rifle origin = pistol grip).")]
        [SerializeField] Vector3 gripOffset = new(0f, 0.06f, -0.08f);
        [Tooltip("Pitch correction so the barrel, not the hand-to-hand line, points forward.")]
        [SerializeField] float rifleTilt = 4f;
        [SerializeField] float forwardGroundSpeed = 3.2f;
        [SerializeField] float backGroundSpeed = 1.95f;
        [SerializeField] float strafeGroundSpeed = 1.79f;
        [SerializeField] float spineAimShare = 0.75f;

        PlayerController pc;
        PlayerLife life;
        Animator anim;
        Transform spine1, spine2, rightHand, leftHand;
        Vector2 blend;

        public GameObject ActiveModel { get; private set; }

        void Awake()
        {
            pc = GetComponent<PlayerController>();
            life = GetComponent<PlayerLife>();
        }

        public override void OnNetworkSpawn()
        {
            // the bot teammate is always the second player's body
            bool host = OwnerClientId == NetworkManager.ServerClientId && !life.IsBot;
            if (hostModel != null) hostModel.SetActive(host);
            if (clientModel != null) clientModel.SetActive(!host);
            ActiveModel = host ? hostModel : clientModel;
            if (ActiveModel == null) return;
            anim = ActiveModel.GetComponentInChildren<Animator>();
            if (anim != null) anim.applyRootMotion = false;
            var bones = new Dictionary<string, Transform>();
            foreach (var t in ActiveModel.GetComponentsInChildren<Transform>(true)) bones.TryAdd(t.name, t);
            bones.TryGetValue("Spine1", out spine1);
            bones.TryGetValue("Spine2", out spine2);
            bones.TryGetValue("RightHand", out rightHand);
            bones.TryGetValue("LeftHand", out leftHand);

            if (IsOwner && !life.IsBot)
            {
                // first person: keep shadows, hide the mesh from our own camera
                foreach (var r in ActiveModel.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                if (rifle != null)
                    foreach (var r in rifle.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
        }

        void Update()
        {
            if (anim == null) return;
            Vector2 v = pc.MoveAnim.Value;
            float speed = v.magnitude;
            Vector2 dir = speed > 0.15f ? v / speed : Vector2.zero;
            float amount = Mathf.Clamp01(speed / 0.8f);
            blend = Vector2.Lerp(blend, dir * amount, 1f - Mathf.Exp(-10f * Time.deltaTime));
            anim.SetFloat(MoveXId, blend.x);
            anim.SetFloat(MoveYId, blend.y);

            float fwd = Mathf.Abs(dir.y), side = Mathf.Abs(dir.x);
            float along = dir.y >= 0f ? forwardGroundSpeed : backGroundSpeed;
            float expected = (along * fwd + strafeGroundSpeed * side) / Mathf.Max(0.01f, fwd + side);
            anim.SetFloat(AnimSpeedId, speed > 0.15f ? Mathf.Clamp(speed / expected, 0.6f, 2.2f) : 1f);
            anim.SetBool(BuildId, pc.BuildAnim.Value);
            anim.SetBool(DeadId, life.Dead.Value);
            if (rifle != null)
            {
                bool show = !life.Dead.Value && !pc.BuildAnim.Value;
                if (rifle.gameObject.activeSelf != show) rifle.gameObject.SetActive(show);
            }
        }

        void LateUpdate()
        {
            if (anim == null || life.Dead.Value) return;
            // bend the upper body with the camera pitch (positive pitch = looking down)
            float pitch = pc.AimPitch.Value * spineAimShare;
            Vector3 axis = transform.right;
            if (spine1 != null) spine1.rotation = Quaternion.AngleAxis(pitch * 0.4f, axis) * spine1.rotation;
            if (spine2 != null) spine2.rotation = Quaternion.AngleAxis(pitch * 0.6f, axis) * spine2.rotation;

            if (rifle != null && rightHand != null && leftHand != null && rifle.gameObject.activeSelf)
            {
                Vector3 f = leftHand.position - rightHand.position;
                if (f.sqrMagnitude < 1e-4f) f = transform.forward;
                var rot = Quaternion.LookRotation(f.normalized, transform.up) * Quaternion.Euler(rifleTilt, 0f, 0f);
                rifle.SetPositionAndRotation(rightHand.position - rot * gripOffset, rot);
            }
        }
    }
}
