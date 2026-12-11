using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace Hallow.Player
{
    /// <summary>First-person movement and mouse look for the owning client.
    /// Movement is owner-authoritative (OwnerNetworkTransform); a few values are
    /// shared so the other player sees the right animation and aim.
    /// On the AI teammate (server-owned) the input comes from <see cref="BotBrain"/>.</summary>
    [RequireComponent(typeof(CharacterController))]
    public class PlayerController : NetworkBehaviour
    {
        public static PlayerController Local { get; private set; }

        /// <summary>Set by AutoPilot (automated tests): extra movement input, local x/y like WASD.</summary>
        public static Vector2 BotMove;

        [SerializeField] Transform cameraRoot;
        [SerializeField] Camera cam;
        [SerializeField] AudioListener listener;
        [SerializeField] float walkSpeed = 4.2f;
        [SerializeField] float sprintSpeed = 6.4f;
        [SerializeField] float jumpHeight = 1.1f;
        [SerializeField] float gravity = -22f;
        [SerializeField] float stickLookSpeed = 170f;

        public readonly NetworkVariable<float> AimPitch =
            new(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        /// <summary>Local-space velocity (x = strafe, y = forward) in m/s for the animator.</summary>
        public readonly NetworkVariable<Vector2> MoveAnim =
            new(Vector2.zero, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        public readonly NetworkVariable<bool> BuildAnim =
            new(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        CharacterController cc;
        PlayerLife life;
        NetworkTransform netTransform;
        float pitch;
        float vy;
        Vector3 planar;
        float buildAnimUntil;
        Vector2 aiMove;
        bool aiSprint;

        public Camera Cam => cam;
        public Transform CameraRoot => cameraRoot;
        public Vector3 Velocity => planar + Vector3.up * vy;
        public bool Sprinting { get; private set; }
        public bool IsBot => life != null && life.IsBot;

        void Awake()
        {
            cc = GetComponent<CharacterController>();
            life = GetComponent<PlayerLife>();
            netTransform = GetComponent<NetworkTransform>();
        }

        public override void OnNetworkSpawn()
        {
            bool mine = IsOwner && !IsBot;
            if (cam != null) cam.enabled = mine;
            if (listener != null) listener.enabled = mine;
            if (mine)
            {
                Local = this;
                HallowInput.Ensure();
                HallowInput.LockCursor(true);
                GameSettings.Apply();
            }
        }

        public override void OnNetworkDespawn()
        {
            if (Local == this) Local = null;
        }

        void Update()
        {
            if (!IsOwner) return;
            bool alive = life == null || life.IsAlive;
            if (IsBot)
            {
                Move(alive);
                SyncAnim();
                return;
            }
            bool canAct = alive && !HallowInput.UiOpen;
            Look(canAct);
            Move(canAct);
            SyncAnim();
        }

        PlayerWeapon weapon;

        void Look(bool canAct)
        {
            if (!canAct) return;
            if (weapon == null) weapon = GetComponent<PlayerWeapon>();
            float zoom = weapon != null ? weapon.LookScale : 1f; // slower look while zoomed in
            Vector2 mouse = HallowInput.LookMouse.ReadValue<Vector2>() * (GameSettings.Sensitivity * zoom);
            Vector2 stick = HallowInput.LookStick.ReadValue<Vector2>() * (stickLookSpeed * Time.deltaTime);
            Vector2 d = mouse + stick;
            if (GameSettings.InvertY) d.y = -d.y;
            transform.Rotate(0f, d.x, 0f, Space.World);
            pitch = Mathf.Clamp(pitch - d.y, -85f, 85f);
            cameraRoot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        void Move(bool canAct)
        {
            float dt = Time.deltaTime;
            Vector2 input = !canAct ? Vector2.zero : IsBot ? aiMove : HallowInput.Move.ReadValue<Vector2>() + BotMove;
            input = Vector2.ClampMagnitude(input, 1f);
            bool sprintHeld = IsBot ? aiSprint : HallowInput.Held(HallowInput.Sprint);
            Sprinting = canAct && sprintHeld && input.y > 0.2f;
            float speed = Sprinting ? sprintSpeed : walkSpeed;
            Vector3 target = (transform.right * input.x + transform.forward * input.y) * speed;
            planar = Vector3.Lerp(planar, target, 1f - Mathf.Exp(-12f * dt));

            if (cc.isGrounded)
            {
                vy = -2f;
                if (canAct && !IsBot && HallowInput.Pressed(HallowInput.Jump)) vy = Mathf.Sqrt(2f * -gravity * jumpHeight);
            }
            vy += gravity * dt;
            if (cc.enabled) cc.Move((planar + Vector3.up * vy) * dt);
        }

        void SyncAnim()
        {
            var local = new Vector2(Vector3.Dot(planar, transform.right), Vector3.Dot(planar, transform.forward));
            if ((local - MoveAnim.Value).sqrMagnitude > 0.04f) MoveAnim.Value = local;
            if (Mathf.Abs(pitch - AimPitch.Value) > 1f) AimPitch.Value = pitch;
            bool building = Time.time < buildAnimUntil;
            if (building != BuildAnim.Value) BuildAnim.Value = building;
        }

        public void PlayBuildAnim(float seconds = 1.2f) => buildAnimUntil = Time.time + seconds;

        /// <summary>Server asks the owner to move (respawn).</summary>
        [Rpc(SendTo.Owner)]
        public void TeleportRpc(Vector3 position, float yaw) => Teleport(position, yaw);

        public void Teleport(Vector3 position, float yaw)
        {
            cc.enabled = false;
            var rot = Quaternion.Euler(0f, yaw, 0f);
            transform.SetPositionAndRotation(position, rot);
            if (netTransform != null && netTransform.CanCommitToTransform) netTransform.Teleport(position, rot, transform.localScale);
            cc.enabled = true;
            planar = Vector3.zero;
            vy = 0f;
            pitch = 0f;
            if (cameraRoot != null) cameraRoot.localRotation = Quaternion.identity;
        }

        /// <summary>AI teammate input (server): local x = strafe, y = forward, like WASD.</summary>
        public void SetAiInput(Vector2 move, bool sprint)
        {
            aiMove = move;
            aiSprint = sprint;
        }

        /// <summary>AI teammate: turn body and view towards a point, at most <paramref name="degPerSec"/>.</summary>
        public void AimTowards(Vector3 point, float degPerSec)
        {
            Vector3 d = point - cameraRoot.position;
            if (d.sqrMagnitude < 0.01f) return;
            float step = degPerSec * Time.deltaTime;
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float newYaw = Mathf.MoveTowardsAngle(transform.eulerAngles.y, yaw, step);
            transform.rotation = Quaternion.Euler(0f, newYaw, 0f);
            float wantPitch = Mathf.Clamp(-Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg, -85f, 85f);
            pitch = Mathf.MoveTowards(pitch, wantPitch, step);
            cameraRoot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        /// <summary>Test helper (AutoPilot): turn the view towards a world point.</summary>
        public void LookAt(Vector3 point)
        {
            Vector3 d = point - cameraRoot.position;
            if (d.sqrMagnitude < 0.01f) return;
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            pitch = Mathf.Clamp(-Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg, -85f, 85f);
            cameraRoot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }
    }
}
