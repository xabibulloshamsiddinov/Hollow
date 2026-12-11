using System.Collections.Generic;
using Hallow.Core;
using Hallow.Player;
using Unity.Netcode;
using UnityEngine;

namespace Hallow.Building
{
    /// <summary>The big New Year tree in the lobby atrium. Several times a game it drops glowing
    /// <see cref="GiftBox"/>es at its foot: after waves 1, 3, 5, 7 and 9 (one per player plus one) and,
    /// in the middle of waves 4 and 8, a single emergency gift. Every drop makes the tree flash.</summary>
    public class GiftTree : NetworkBehaviour
    {
        public static GiftTree Instance { get; private set; }
        static readonly int FlashId = Shader.PropertyToID("_HallowTreeFlash");

        [SerializeField] GameObject giftPrefab;
        [SerializeField] Transform[] dropPoints;
        [SerializeField] int[] dropAfterWaves = { 1, 3, 5, 7, 9 };
        [SerializeField] int[] midCombatWaves = { 4, 8 };
        [SerializeField] float midCombatDelay = 40f;
        [SerializeField] ParticleSystem burst;
        [SerializeField] Light[] flashLights;

        /// <summary>How many drops so far (clients flash the tree when it changes).</summary>
        public readonly NetworkVariable<int> Drops = new(0);

        readonly List<NetworkObject> live = new();
        GameManager subscribed;
        float combatStart, flashUntil;
        int midDropWave = -1;
        float[] baseIntensity;

        void Awake()
        {
            Instance = this;
            if (flashLights != null)
            {
                baseIntensity = new float[flashLights.Length];
                for (int i = 0; i < flashLights.Length; i++)
                    baseIntensity[i] = flashLights[i] != null ? flashLights[i].intensity : 0f;
            }
        }

        public override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (subscribed != null) subscribed.State.OnValueChanged -= OnState;
            base.OnDestroy();
        }

        public override void OnNetworkSpawn() => Drops.OnValueChanged += OnDrop;

        public override void OnNetworkDespawn() => Drops.OnValueChanged -= OnDrop;

        void OnDrop(int a, int b)
        {
            flashUntil = Time.time + 4f;
            if (burst != null) burst.Play(true);
        }

        void Update()
        {
            float flash = Time.time < flashUntil ? 2.5f * Mathf.Abs(Mathf.Sin(Time.time * 9f)) : 0f;
            Shader.SetGlobalFloat(FlashId, flash);
            if (flashLights != null)
            {
                float k = 1f + flash;
                for (int i = 0; i < flashLights.Length; i++)
                    if (flashLights[i] != null) flashLights[i].intensity = baseIntensity[i] * k;
            }
            if (!IsServer || !IsSpawned) return;
            var gm = GameManager.Instance;
            if (gm != subscribed)
            {
                if (subscribed != null) subscribed.State.OnValueChanged -= OnState;
                subscribed = gm;
                if (gm != null) gm.State.OnValueChanged += OnState;
            }
            if (gm == null || gm.State.Value != GameState.Combat) return;
            int wave = gm.Wave.Value;
            if (midDropWave != wave && Contains(midCombatWaves, wave) && Time.time - combatStart > midCombatDelay)
            {
                midDropWave = wave;
                if (ServerDrop(1) > 0) gm.Announce("Archa yana sovg'a tashladi! Tez oling (E)");
            }
        }

        void OnState(GameState old, GameState now)
        {
            var gm = GameManager.Instance;
            if (gm == null) return;
            if (now == GameState.Combat) combatStart = Time.time;
            if (old == GameState.Combat && now == GameState.Build && Contains(dropAfterWaves, gm.Wave.Value))
            {
                int n = ServerDrop(PlayerLife.HumanCount + 1);
                if (n > 0) gm.Announce($"Bayram archasi {n} ta sovg'a tashladi! Archa tagiga boring va oching (E)");
            }
        }

        static bool Contains(int[] list, int v)
        {
            if (list == null) return false;
            foreach (int x in list)
                if (x == v) return true;
            return false;
        }

        /// <summary>Server: put up to `count` gifts on free drop points. Returns how many.</summary>
        public int ServerDrop(int count)
        {
            if (!IsServer || giftPrefab == null || dropPoints == null || dropPoints.Length == 0) return 0;
            live.RemoveAll(n => n == null || !n.IsSpawned);
            var free = new List<Transform>();
            foreach (var p in dropPoints)
            {
                if (p == null) continue;
                bool taken = false;
                foreach (var g in live)
                    if ((g.transform.position - p.position).sqrMagnitude < 1f) taken = true;
                if (!taken) free.Add(p);
            }
            int made = 0;
            while (made < count && free.Count > 0)
            {
                int i = Random.Range(0, free.Count);
                var p = free[i];
                free.RemoveAt(i);
                var go = Instantiate(giftPrefab, p.position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                var no = go.GetComponent<NetworkObject>();
                no.Spawn(true);
                live.Add(no);
                made++;
            }
            if (made > 0) Drops.Value++;
            return made;
        }
    }
}
