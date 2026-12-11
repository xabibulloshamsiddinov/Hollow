using System;
using Hallow.Enemies;
using Hallow.Net;
using Hallow.Player;
using Unity.Netcode;
using UnityEngine;

namespace Hallow.Core
{
    /// <summary>Server-run match flow: Lobby -> (Build -> Combat) x waves -> Victory / Defeat.
    /// Holds the shared team coins and the "ready" flags. When fewer than two people play,
    /// an AI teammate (bot prefab) takes the empty slot.</summary>
    public class GameManager : NetworkBehaviour
    {
        public static GameManager Instance { get; private set; }

        [SerializeField] GameConfig config;
        [SerializeField] WaveManager waves;
        [SerializeField] GameObject playerPrefab;
        [Tooltip("AI teammate spawned when only one person plays.")]
        [SerializeField] GameObject botPrefab;
        [SerializeField] Transform[] playerSpawns;
        [SerializeField] CampusBuilding building;

        public readonly NetworkVariable<GameState> State = new(GameState.Lobby);
        public readonly NetworkVariable<int> Wave = new(0);
        public readonly NetworkVariable<double> PhaseEnd = new(0);
        public readonly NetworkVariable<int> Coins = new(0);
        public readonly NetworkVariable<int> Kills = new(0);
        public readonly NetworkVariable<int> ZombiesLeft = new(0);
        public NetworkList<ulong> Ready;

        /// <summary>Local event for HUD toasts (every peer).</summary>
        public event Action<string> Announced;

        /// <summary>Tests can turn the AI teammate off to keep their numbers exact.</summary>
        public static bool BotTeammates = true;

        Wallet wallet;
        PlayerLife bot;

        public GameConfig Config => config;
        public CampusBuilding Building => building;
        public int TotalWaves => config != null ? config.waves.Count : 0;
        public bool IsPlaying => State.Value == GameState.Build || State.Value == GameState.Combat;

        public float PhaseRemaining
        {
            get
            {
                if (NetworkManager == null) return 0f;
                return Mathf.Max(0f, (float)(PhaseEnd.Value - NetworkManager.ServerTime.Time));
            }
        }

        void Awake()
        {
            Instance = this;
            Ready = new NetworkList<ulong>();
        }

        public override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            wallet = new Wallet(config.startCoins);
            Coins.Value = wallet.Coins;
            State.Value = GameState.Lobby;
            if (building != null)
            {
                building.Health.SetMax(config.buildingMaxHp);
                building.Health.ServerDied += _ => OnBuildingDestroyed();
            }
            NetworkManager.OnClientConnectedCallback += SpawnPlayerFor;
            NetworkManager.OnClientDisconnectCallback += OnClientLeft;
            foreach (var id in NetworkManager.ConnectedClientsIds) SpawnPlayerFor(id);
            // single player (menu "PLAY"): no lobby, the bot joins and the build phase starts at once
            if (ConnectionManager.Solo) ServerStartMatch();
        }

        public override void OnNetworkDespawn()
        {
            if (NetworkManager != null)
            {
                NetworkManager.OnClientConnectedCallback -= SpawnPlayerFor;
                NetworkManager.OnClientDisconnectCallback -= OnClientLeft;
            }
        }

        // ------------------------------------------------------------- players

        void SpawnPlayerFor(ulong clientId)
        {
            if (!IsServer || playerPrefab == null) return;
            var client = NetworkManager.ConnectedClients.TryGetValue(clientId, out var c) ? c : null;
            if (client != null && client.PlayerObject != null) return;
            Transform spawn = SpawnPoint(clientId);
            var go = Instantiate(playerPrefab, spawn.position, spawn.rotation);
            go.GetComponent<NetworkObject>().SpawnAsPlayerObject(clientId, true);
            if (ConnectionManager.Solo) return;
            Announce(clientId == NetworkManager.ServerClientId ? "Server ochildi. Do'stingiz ulanishini kuting." : "2-o'yinchi ulandi!");
            ServerUpdateBot();
        }

        /// <summary>Server: a bot fills the second slot while a match runs with one human;
        /// it leaves when a second person joins.</summary>
        void ServerUpdateBot()
        {
            if (!IsServer || botPrefab == null) return;
            bool matchOn = State.Value != GameState.Lobby && State.Value != GameState.Victory && State.Value != GameState.Defeat;
            bool want = BotTeammates && matchOn && NetworkManager.ConnectedClientsIds.Count < ConnectionManager.MaxPlayers;
            if (want && bot == null)
            {
                var spawn = playerSpawns[Mathf.Clamp(1, 0, playerSpawns.Length - 1)];
                var go = Instantiate(botPrefab, spawn.position, spawn.rotation);
                go.GetComponent<NetworkObject>().Spawn(true);
                bot = go.GetComponent<PlayerLife>();
                Announce("Sherigingiz — bot. U siz bilan birga universitetni himoya qiladi.");
            }
            else if (!want && bot != null)
            {
                if (bot.IsSpawned) bot.NetworkObject.Despawn(true);
                bot = null;
                Announce("Bot sherik o'rnini 2-o'yinchiga bo'shatdi.");
            }
        }

        public Transform SpawnPoint(ulong clientId)
        {
            int i = clientId == NetworkManager.ServerClientId ? 0 : 1;
            return playerSpawns[Mathf.Clamp(i, 0, playerSpawns.Length - 1)];
        }

        /// <summary>The bot teammate takes the second player's spot.</summary>
        public Transform SpawnPointFor(PlayerLife p) =>
            p.IsBot ? playerSpawns[Mathf.Clamp(1, 0, playerSpawns.Length - 1)] : SpawnPoint(p.OwnerClientId);

        void OnClientLeft(ulong clientId)
        {
            if (!IsServer) return;
            Ready.Remove(clientId);
            if (clientId == NetworkManager.ServerClientId) return;
            Announce("2-o'yinchi chiqib ketdi.");
            StartCoroutine(BotAfterLeave());
        }

        System.Collections.IEnumerator BotAfterLeave()
        {
            yield return null; // the client is removed from ConnectedClientsIds after this callback
            ServerUpdateBot();
        }

        // ------------------------------------------------------------- flow

        void Update()
        {
            if (!IsServer || !IsSpawned) return;
            switch (State.Value)
            {
                case GameState.Build:
                    if (NetworkManager.ServerTime.Time >= PhaseEnd.Value || AllReady()) BeginCombat();
                    break;
                case GameState.Combat:
                    waves.Tick();
                    ZombiesLeft.Value = waves.Remaining;
                    if (!waves.Spawning && waves.AliveCount == 0) WaveCleared();
                    break;
            }
        }

        bool AllReady()
        {
            int players = NetworkManager.ConnectedClientsIds.Count;
            return players > 0 && Ready.Count >= players;
        }

        /// <summary>Host presses "Start" in the lobby.</summary>
        [Rpc(SendTo.Server)]
        public void StartGameRpc(RpcParams rpc = default)
        {
            if (rpc.Receive.SenderClientId != NetworkManager.ServerClientId) return;
            ServerStartMatch();
        }

        void ServerStartMatch()
        {
            if (!IsServer || State.Value != GameState.Lobby) return;
            Wave.Value = 0;
            Kills.Value = 0;
            StartBuildPhase(config.firstBuildPhase);
            Announce("O'yin boshlandi! Binoda omon qoling: generatorni himoya qiling, eshik-derazalarni mustahkamlang (E), tayyor bo'lsangiz F.");
            ServerUpdateBot();
        }

        /// <summary>Automated tests only (AutoPilot -hw-startwave): the next combat phase is wave
        /// <paramref name="wave"/>, with coins as if the earlier waves had been played.</summary>
        public void ServerDebugSkipTo(int wave, int coins)
        {
            if (!IsServer || State.Value != GameState.Build || Wave.Value != 0) return;
            Wave.Value = Mathf.Clamp(wave, 1, TotalWaves) - 1;
            ServerAddCoins(coins);
            Debug.Log($"[GameManager] debug: next wave is {Wave.Value + 1}");
        }

        [Rpc(SendTo.Server)]
        public void ToggleReadyRpc(RpcParams rpc = default)
        {
            if (State.Value != GameState.Build) return;
            ulong id = rpc.Receive.SenderClientId;
            if (Ready.Contains(id)) Ready.Remove(id);
            else Ready.Add(id);
        }

        void StartBuildPhase(float seconds)
        {
            Ready.Clear();
            PhaseEnd.Value = NetworkManager.ServerTime.Time + seconds;
            State.Value = GameState.Build;
        }

        void BeginCombat()
        {
            Ready.Clear();
            Wave.Value++;
            var wave = config.waves[Mathf.Clamp(Wave.Value - 1, 0, config.waves.Count - 1)];
            waves.Begin(wave);
            ZombiesLeft.Value = waves.Remaining;
            State.Value = GameState.Combat;
            bool boss = wave.entries.Exists(e => e.kind == ZombieKind.Boss && e.count > 0);
            Announce($"{Wave.Value}-to'lqin boshlandi!" + (boss ? " Ehtiyot bo'ling: BOSS keladi!" : ""));
        }

        void WaveCleared()
        {
            var wave = config.waves[Mathf.Clamp(Wave.Value - 1, 0, config.waves.Count - 1)];
            ServerAddCoins(wave.clearBonus);
            if (Wave.Value >= TotalWaves)
            {
                State.Value = GameState.Victory;
                Announce("G'ALABA! Universitet himoya qilindi!");
                return;
            }
            Announce($"{Wave.Value}-to'lqin tugadi! +{wave.clearBonus} tanga");
            StartBuildPhase(config.buildPhase);
        }

        void OnBuildingDestroyed()
        {
            if (State.Value == GameState.Defeat || State.Value == GameState.Victory) return;
            waves.Stop();
            State.Value = GameState.Defeat;
            Announce("Generator yo'q qilindi... Universitet zombilar qo'liga o'tdi.");
        }

        // ------------------------------------------------------------- economy

        public void ServerAddCoins(int amount)
        {
            if (!IsServer) return;
            wallet.Add(amount);
            Coins.Value = wallet.Coins;
        }

        public bool ServerTrySpend(int cost)
        {
            if (!IsServer || !wallet.TrySpend(cost)) return false;
            Coins.Value = wallet.Coins;
            return true;
        }

        public void ServerOnZombieKilled(ZombieDefinition def)
        {
            if (!IsServer || def == null) return;
            if (State.Value == GameState.Victory || State.Value == GameState.Defeat) return; // game over: no more rewards
            Kills.Value++;
            ServerAddCoins(def.reward);
        }

        // ------------------------------------------------------------- messages

        public void Announce(string text)
        {
            if (IsServer) AnnounceRpc(text);
        }

        public void AnnounceTo(ulong clientId, string text)
        {
            if (IsServer) AnnounceToRpc(text, RpcTarget.Single(clientId, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.Everyone)]
        void AnnounceRpc(string text) => Announced?.Invoke(text);

        [Rpc(SendTo.SpecifiedInParams)]
        void AnnounceToRpc(string text, RpcParams rpc) => Announced?.Invoke(text);

        /// <summary>Local-only toast (no network).</summary>
        public void LocalToast(string text) => Announced?.Invoke(text);
    }
}
