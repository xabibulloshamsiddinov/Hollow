using Hallow.Player;
using Unity.Netcode;
using UnityEngine;

namespace Hallow.Building
{
    /// <summary>The first-aid room: once its <see cref="RoomLock"/> is open, players standing inside
    /// slowly heal (server). Size is the room box around this transform.</summary>
    public class MedBay : MonoBehaviour
    {
        [SerializeField] RoomLock roomLock;
        [SerializeField] Vector3 size = new(6f, 3.5f, 6f);
        [SerializeField] float healPerSecond = 14f;
        [SerializeField] Light glow;

        float next;

        void Update()
        {
            bool open = roomLock == null || roomLock.Unlocked.Value;
            if (glow != null && glow.enabled != open) glow.enabled = open;
            var nm = NetworkManager.Singleton;
            if (!open || nm == null || !nm.IsServer || Time.time < next) return;
            next = Time.time + 0.25f;
            var box = new Bounds(transform.position + Vector3.up * size.y * 0.5f, size);
            foreach (var p in PlayerLife.All)
                if (p != null && p.IsAlive && box.Contains(p.transform.position + Vector3.up * 0.5f))
                    p.Health.ServerHeal(healPerSecond * 0.25f);
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.green;
            Gizmos.DrawWireCube(transform.position + Vector3.up * size.y * 0.5f, size);
        }
    }
}
