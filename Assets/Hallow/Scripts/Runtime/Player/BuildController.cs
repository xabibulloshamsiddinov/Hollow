using System.Collections.Generic;
using Hallow.Building;
using Hallow.Combat;
using Hallow.Core;
using Unity.Netcode;
using UnityEngine;

namespace Hallow.Player
{
    /// <summary>Build mode: B opens it, 1/2/3 pick turret / cannon / barricade, a ghost
    /// snaps to a 1 m grid in front of the player, left click asks the server to build.</summary>
    public class BuildController : NetworkBehaviour
    {
        public const float Reach = 9f;
        public const float Grid = 1f;
        public const float AreaHalfSize = 58f;

        [SerializeField] Material ghostValid;
        [SerializeField] Material ghostInvalid;

        public bool Active { get; private set; }
        public BuildKind Selected { get; private set; } = BuildKind.MgTurret;
        public bool GhostOk { get; private set; }
        public string GhostReason { get; private set; } = "";

        PlayerController pc;
        PlayerLife life;
        readonly Dictionary<BuildKind, GameObject> ghosts = new();
        readonly List<Renderer> ghostRenderers = new();
        GameObject ghost;
        float yaw;
        bool rotateHeld;
        Vector3 ghostPos;

        static readonly Collider[] Overlap = new Collider[8];

        void Awake()
        {
            pc = GetComponent<PlayerController>();
            life = GetComponent<PlayerLife>();
        }

        public override void OnNetworkDespawn()
        {
            foreach (var g in ghosts.Values)
                if (g != null) Destroy(g);
            ghosts.Clear();
        }

        static GameConfig Config => GameManager.Instance != null ? GameManager.Instance.Config : null;

        public BuildableDefinition Def(BuildKind kind) => Config != null ? Config.Buildable(kind) : null;

        void Update()
        {
            if (!IsOwner || life.IsBot) return;
            var gm = GameManager.Instance;
            bool allowed = gm != null && gm.IsPlaying && life.IsAlive;
            if (!allowed)
            {
                SetActive(false);
                return;
            }
            if (HallowInput.Pressed(HallowInput.Build)) SetActive(!Active);
            if (HallowInput.Pressed(HallowInput.Slot1)) Select(BuildKind.MgTurret);
            if (HallowInput.Pressed(HallowInput.Slot2)) Select(BuildKind.Cannon);
            if (HallowInput.Pressed(HallowInput.Slot3)) Select(BuildKind.Barricade);
            if (!Active) return;
            if (HallowInput.Pressed(HallowInput.Cancel))
            {
                SetActive(false);
                return;
            }

            float r = HallowInput.UiOpen ? 0f : HallowInput.Rotate.ReadValue<float>();
            if (Mathf.Abs(r) > 0.5f)
            {
                if (!rotateHeld) yaw = PlacementRules.SnapYaw(yaw + Mathf.Sign(r) * 45f);
                rotateHeld = true;
            }
            else rotateHeld = false;

            UpdateGhost();
            if (HallowInput.Pressed(HallowInput.Fire))
            {
                if (GhostOk) Place(Selected, ghostPos, yaw);
                else gm.LocalToast(GhostReason);
            }
        }

        public void Select(BuildKind kind)
        {
            Selected = kind;
            SetActive(true);
            ShowGhost();
        }

        public void SetActive(bool on)
        {
            if (Active == on) return;
            Active = on;
            if (on)
            {
                yaw = PlacementRules.SnapYaw(transform.eulerAngles.y);
                ShowGhost();
            }
            else if (ghost != null) ghost.SetActive(false);
        }

        void ShowGhost()
        {
            if (ghost != null) ghost.SetActive(false);
            if (!Active) return;
            if (!ghosts.TryGetValue(Selected, out ghost) || ghost == null)
            {
                var def = Def(Selected);
                ghost = def != null && def.prefab != null ? MakeGhost(def.prefab) : null;
                ghosts[Selected] = ghost;
            }
            if (ghost != null) ghost.SetActive(true);
        }

        /// <summary>Visual-only copy of a buildable prefab (meshes, no colliders/network).</summary>
        GameObject MakeGhost(GameObject prefab)
        {
            var root = new GameObject("Ghost_" + prefab.name) { layer = Layers.Ghost };
            Matrix4x4 inv = prefab.transform.worldToLocalMatrix;
            foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || mf.sharedMesh == null) continue;
                var part = new GameObject(mf.name) { layer = Layers.Ghost };
                part.transform.SetParent(root.transform, false);
                Matrix4x4 m = inv * mf.transform.localToWorldMatrix;
                part.transform.localPosition = m.GetColumn(3);
                part.transform.localRotation = m.rotation;
                part.transform.localScale = m.lossyScale;
                part.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                var r = part.AddComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.sharedMaterial = ghostValid;
            }
            root.SetActive(false);
            return root;
        }

        void UpdateGhost()
        {
            var def = Def(Selected);
            if (ghost == null || def == null)
            {
                GhostOk = false;
                GhostReason = "Bu inshoot mavjud emas.";
                return;
            }
            Ray ray = pc.Cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            Vector3 p;
            bool onGround = Physics.Raycast(ray, out var hit, Reach + 4f, Layers.GroundMask, QueryTriggerInteraction.Ignore)
                            && hit.normal.y > 0.8f;
            if (onGround) p = hit.point;
            else
            {
                // aim at the sky: put the ghost at max reach on the player's level
                Vector3 f = ray.direction;
                f.y = 0f;
                p = transform.position + f.normalized * Reach * 0.7f;
            }
            p = PlacementRules.Snap(p, Grid);
            if (Physics.Raycast(p + Vector3.up * 3f, Vector3.down, out var down, 6f, Layers.GroundMask, QueryTriggerInteraction.Ignore))
                p.y = down.point.y;
            ghostPos = p;
            ghost.transform.SetPositionAndRotation(p, Quaternion.Euler(0f, yaw, 0f));

            GhostOk = Validate(def, p, yaw, transform.position, out string reason, onGround)
                      && GameManager.Instance.Coins.Value >= def.cost;
            if (string.IsNullOrEmpty(reason) && !GhostOk) reason = $"Tanga yetmaydi ({def.cost} kerak).";
            GhostReason = reason;
            var mat = GhostOk ? ghostValid : ghostInvalid;
            ghost.GetComponentsInChildren(ghostRenderers);
            foreach (var r in ghostRenderers) r.sharedMaterial = mat;
        }

        /// <summary>Placement check shared by the client ghost and the server.</summary>
        public static bool Validate(BuildableDefinition def, Vector3 p, float yaw, Vector3 playerPos, out string reason,
            bool onGround = true, float reachSlack = 0f)
        {
            reason = "";
            if (!onGround)
            {
                reason = "Yerga qarating.";
                return false;
            }
            if (!PlacementRules.WithinReach(playerPos, p, Reach + reachSlack))
            {
                reason = "Juda uzoq.";
                return false;
            }
            if (!PlacementRules.InsideArea(p, Vector3.zero, AreaHalfSize))
            {
                reason = "Kampus hududidan tashqarida.";
                return false;
            }
            Vector3 half = def.size * 0.5f * 0.95f;
            Vector3 centre = p + Vector3.up * (def.size.y * 0.5f + 0.08f);
            int n = Physics.OverlapBoxNonAlloc(centre, half, Overlap, Quaternion.Euler(0f, yaw, 0f), Layers.BlockMask,
                QueryTriggerInteraction.Ignore);
            if (n > 0)
            {
                reason = "Joy band.";
                return false;
            }
            return true;
        }

        void Place(BuildKind kind, Vector3 p, float y)
        {
            pc.PlayBuildAnim();
            RequestBuildRpc((byte)kind, p, y);
        }

        [Rpc(SendTo.Server)]
        void RequestBuildRpc(byte kind, Vector3 position, float yawDeg, RpcParams rpc = default)
        {
            var gm = GameManager.Instance;
            ulong sender = rpc.Receive.SenderClientId;
            if (gm == null || !gm.IsPlaying || !life.IsAlive) return;
            var def = Def((BuildKind)kind);
            if (def == null || def.prefab == null) return;
            if (!Validate(def, position, yawDeg, transform.position, out string reason, true, 2f))
            {
                gm.AnnounceTo(sender, reason);
                return;
            }
            if (!gm.ServerTrySpend(def.cost))
            {
                gm.AnnounceTo(sender, $"Tanga yetmaydi ({def.cost} kerak).");
                return;
            }
            var go = Instantiate(def.prefab, position, Quaternion.Euler(0f, PlacementRules.SnapYaw(yawDeg), 0f));
            go.GetComponent<NetworkObject>().Spawn(true);
            gm.AnnounceTo(sender, $"{def.displayName} qurildi (-{def.cost}).");
        }

        /// <summary>AutoPilot / tests: place a buildable right in front of the player.</summary>
        public bool TryPlaceInFront(BuildKind kind, float distance = 4f)
        {
            var def = Def(kind);
            if (def == null) return false;
            Vector3 f = transform.forward;
            f.y = 0f;
            Vector3 p = PlacementRules.Snap(transform.position + f.normalized * distance, Grid);
            if (Physics.Raycast(p + Vector3.up * 3f, Vector3.down, out var down, 6f, Layers.GroundMask, QueryTriggerInteraction.Ignore))
                p.y = down.point.y;
            float y = PlacementRules.SnapYaw(transform.eulerAngles.y);
            if (!Validate(def, p, y, transform.position, out _)) return false;
            Place(kind, p, y);
            return true;
        }
    }
}
