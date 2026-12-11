using System;
using System.Collections.Generic;
using UnityEngine;

namespace Hallow.Core
{
    [Serializable]
    public struct WaveEntry
    {
        public ZombieKind kind;
        public int count;
        [Tooltip("Seconds between two spawns of this entry.")]
        public float interval;
    }

    /// <summary>One wave: what spawns and how fast. Created by Hallow > Setup Project.</summary>
    [CreateAssetMenu(menuName = "Hallow/Wave Config")]
    public class WaveConfig : ScriptableObject
    {
        public int number = 1;
        public List<WaveEntry> entries = new();
        [Tooltip("Coins given to the team when the wave is cleared.")]
        public int clearBonus = 50;

        public int TotalCount
        {
            get
            {
                int n = 0;
                foreach (var e in entries) n += Mathf.Max(0, e.count);
                return n;
            }
        }

        /// <summary>Spawn order: entries are interleaved so a wave never starts with all tanks.
        /// Bosses always come last.</summary>
        public List<ZombieKind> BuildSpawnQueue()
        {
            var queue = new List<ZombieKind>();
            var left = new List<int>();
            foreach (var e in entries) left.Add(e.kind == ZombieKind.Boss ? 0 : Mathf.Max(0, e.count));
            bool any = true;
            while (any)
            {
                any = false;
                for (int i = 0; i < entries.Count; i++)
                {
                    if (left[i] <= 0) continue;
                    // walkers come in small groups, others one at a time
                    int burst = entries[i].kind == ZombieKind.Walker ? 3 : 1;
                    for (int b = 0; b < burst && left[i] > 0; b++)
                    {
                        queue.Add(entries[i].kind);
                        left[i]--;
                    }
                    any = true;
                }
            }
            foreach (var e in entries)
                if (e.kind == ZombieKind.Boss)
                    for (int i = 0; i < e.count; i++) queue.Add(ZombieKind.Boss);
            return queue;
        }

        public float IntervalFor(ZombieKind kind)
        {
            foreach (var e in entries)
                if (e.kind == kind) return Mathf.Max(0.2f, e.interval);
            return 1f;
        }
    }
}
