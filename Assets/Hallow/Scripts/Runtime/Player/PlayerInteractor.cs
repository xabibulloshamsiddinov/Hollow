using Hallow.Building;
using Hallow.Core;
using Unity.Netcode;
using UnityEngine;

namespace Hallow.Player
{
    /// <summary>The local player's "use" key (E): finds the <see cref="Interactable"/> in front of the
    /// camera, exposes its prompt for the HUD and asks the server to use it.</summary>
    [RequireComponent(typeof(PlayerController), typeof(PlayerLife))]
    public class PlayerInteractor : NetworkBehaviour
    {
        public static PlayerInteractor Local { get; private set; }

        PlayerController pc;
        PlayerLife life;
        BuildController build;
        float nextUse;

        /// <summary>What E would do now (null = nothing in reach).</summary>
        public Interactable Focus { get; private set; }
        public string PromptText { get; private set; }
        public int PromptCost { get; private set; }

        void Awake()
        {
            pc = GetComponent<PlayerController>();
            life = GetComponent<PlayerLife>();
            build = GetComponent<BuildController>();
        }

        public override void OnNetworkDespawn()
        {
            if (Local == this) Local = null;
        }

        void Update()
        {
            if (!IsSpawned || !IsOwner || pc.IsBot || pc.Cam == null) return;
            Local = this;
            Focus = null;
            PromptText = null;
            var gm = GameManager.Instance;
            if (gm == null || !gm.IsPlaying || !life.IsAlive || (build != null && build.Active)) return;

            Transform cam = pc.Cam.transform;
            Focus = Pick(cam.position, cam.forward, life, out string text, out int cost);
            PromptText = text;
            PromptCost = cost;
            if (Focus != null && HallowInput.Pressed(HallowInput.Interact) && Time.time >= nextUse)
            {
                nextUse = Time.time + 0.3f;
                UseRpc(new NetworkBehaviourReference(Focus));
            }
        }

        /// <summary>Best interactable from an eye position and direction (in reach, roughly in view, not
        /// behind a wall).</summary>
        public static Interactable Pick(Vector3 eye, Vector3 forward, PlayerLife who, out string text, out int cost)
        {
            Interactable best = null;
            float bestScore = float.MinValue;
            text = null;
            cost = 0;
            int wallMask = Layers.Mask(Layers.Environment);
            foreach (var it in Interactable.All)
            {
                if (it == null || !it.isActiveAndEnabled) continue;
                Vector3 d = it.Point - eye;
                float dist = d.magnitude;
                if (dist > it.UseRange + 0.8f) continue;
                Vector3 dir = dist > 0.01f ? d / dist : forward;
                float dot = Vector3.Dot(forward, dir);
                if (dot < 0.6f && dist > 1.3f) continue;
                float score = dot * 2f - dist * 0.25f;
                if (score <= bestScore) continue;
                if (dist > 0.5f && Physics.Linecast(eye, it.Point - dir * 0.35f, wallMask, QueryTriggerInteraction.Ignore)) continue;
                if (!it.Describe(who, out string t, out int c)) continue;
                best = it;
                bestScore = score;
                text = t;
                cost = c;
            }
            return best;
        }

        [Rpc(SendTo.Server)]
        void UseRpc(NetworkBehaviourReference target)
        {
            if (!target.TryGet(out Interactable it) || it == null) return;
            var gm = GameManager.Instance;
            if (gm == null || !gm.IsPlaying || !life.IsAlive) return;
            if (Vector3.Distance(pc.CameraRoot.position, it.Point) > it.UseRange + 2.5f) return;
            it.ServerUse(life);
        }
    }
}
