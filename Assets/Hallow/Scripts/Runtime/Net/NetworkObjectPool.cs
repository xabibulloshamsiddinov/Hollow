using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Hallow.Net
{
    /// <summary>Reuses zombie NetworkObjects instead of instantiating one per spawn.
    /// Registered on every peer (server and clients) as a prefab instance handler.
    /// Instances are created on demand (never while the scene loads, otherwise Netcode
    /// would treat them as in-scene placed objects) and are never re-parented.</summary>
    public class NetworkObjectPool : MonoBehaviour
    {
        public static NetworkObjectPool Instance { get; private set; }

        [SerializeField] List<GameObject> prefabs = new();
        [Tooltip("Unused: kept so old scenes still deserialize. Instances are created on demand.")]
        [SerializeField] int prewarmPerPrefab;

        readonly Dictionary<GameObject, Stack<NetworkObject>> pools = new();
        readonly List<GameObject> registered = new();
        NetworkManager registeredWith;

        class Handler : INetworkPrefabInstanceHandler
        {
            readonly GameObject prefab;
            readonly NetworkObjectPool pool;

            public Handler(GameObject prefab, NetworkObjectPool pool)
            {
                this.prefab = prefab;
                this.pool = pool;
            }

            public NetworkObject Instantiate(ulong ownerClientId, Vector3 position, Quaternion rotation)
                => pool.Take(prefab, position, rotation);

            public void Destroy(NetworkObject networkObject) => pool.Return(prefab, networkObject);
        }

        void Awake()
        {
            Instance = this;
            var nm = NetworkManager.Singleton;
            if (nm == null) return;
            registeredWith = nm;
            foreach (var p in prefabs)
            {
                if (p == null) continue;
                pools[p] = new Stack<NetworkObject>();
                if (nm.PrefabHandler.AddHandler(p, new Handler(p, this))) registered.Add(p);
            }
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (registeredWith != null && registeredWith.PrefabHandler != null)
                foreach (var p in registered)
                    registeredWith.PrefabHandler.RemoveHandler(p);
        }

        /// <summary>An instance placed at the given pose, active, not spawned yet.</summary>
        public NetworkObject Take(GameObject prefab, Vector3 position, Quaternion rotation)
        {
            if (!pools.TryGetValue(prefab, out var stack))
            {
                stack = new Stack<NetworkObject>();
                pools[prefab] = stack;
            }
            while (stack.Count > 0)
            {
                var pooled = stack.Pop();
                if (pooled == null) continue; // destroyed with a scene
                pooled.transform.SetPositionAndRotation(position, rotation);
                pooled.gameObject.SetActive(true);
                return pooled;
            }
            var go = Instantiate(prefab, position, rotation);
            return go.GetComponent<NetworkObject>();
        }

        public void Return(GameObject prefab, NetworkObject no)
        {
            if (no == null) return;
            no.gameObject.SetActive(false);
            if (!pools.TryGetValue(prefab, out var stack))
            {
                stack = new Stack<NetworkObject>();
                pools[prefab] = stack;
            }
            stack.Push(no);
        }

        /// <summary>Server: take from the pool and spawn on the network.</summary>
        public NetworkObject Spawn(GameObject prefab, Vector3 position, Quaternion rotation)
        {
            var no = Take(prefab, position, rotation);
            no.Spawn(true);
            return no;
        }
    }
}
