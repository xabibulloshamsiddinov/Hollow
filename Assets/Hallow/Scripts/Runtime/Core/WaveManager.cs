using System.Collections.Generic;
using Hallow.Enemies;
using Hallow.Net;
using UnityEngine;
using UnityEngine.AI;

namespace Hallow.Core
{
    /// <summary>Server only: turns a WaveConfig into zombies at the campus gates.</summary>
    public class WaveManager : MonoBehaviour
    {
        [SerializeField] GameConfig config;
        [SerializeField] Transform[] spawnPoints;
        [SerializeField] float spawnScatter = 3f;

        List<ZombieKind> queue;
        int next;
        float nextTime;
        WaveConfig current;
        int lastGate = -1;

        public bool Spawning => queue != null && next < queue.Count;
        public int AliveCount
        {
            get
            {
                int n = 0;
                foreach (var z in ZombieAI.Active)
                    if (z != null && z.IsAlive) n++;
                return n;
            }
        }

        public int Remaining => (queue == null ? 0 : queue.Count - next) + AliveCount;

        public void Begin(WaveConfig wave)
        {
            current = wave;
            queue = wave.BuildSpawnQueue();
            next = 0;
            nextTime = Time.time + 2f;
        }

        public void Stop()
        {
            queue = null;
            next = 0;
        }

        public void Tick()
        {
            if (!Spawning || Time.time < nextTime) return;
            if (AliveCount >= config.maxAliveZombies) return;
            var kind = queue[next];
            if (SpawnZombie(kind) != null) next++;
            nextTime = Time.time + current.IntervalFor(kind) * Random.Range(0.7f, 1.3f);
        }

        public ZombieAI SpawnZombie(ZombieKind kind, int gate = -1)
        {
            var def = config.Zombie(kind);
            if (def == null || def.prefab == null || spawnPoints == null || spawnPoints.Length == 0) return null;
            if (gate < 0)
            {
                // spread across gates, never the same gate twice in a row when possible
                gate = Random.Range(0, spawnPoints.Length);
                if (spawnPoints.Length > 1 && gate == lastGate) gate = (gate + 1) % spawnPoints.Length;
            }
            lastGate = gate;
            Transform sp = spawnPoints[gate];
            Vector3 p = sp.position + Random.insideUnitSphere * spawnScatter;
            p.y = sp.position.y;
            if (NavMesh.SamplePosition(p, out var hit, 4f, NavMesh.AllAreas)) p = hit.position;
            var rot = sp.rotation;
            var pool = NetworkObjectPool.Instance;
            var no = pool != null
                ? pool.Spawn(def.prefab, p, rot)
                : SpawnPlain(def.prefab, p, rot);
            return no.GetComponent<ZombieAI>();
        }

        static Unity.Netcode.NetworkObject SpawnPlain(GameObject prefab, Vector3 p, Quaternion r)
        {
            var go = Instantiate(prefab, p, r);
            var no = go.GetComponent<Unity.Netcode.NetworkObject>();
            no.Spawn(true);
            return no;
        }
    }
}
