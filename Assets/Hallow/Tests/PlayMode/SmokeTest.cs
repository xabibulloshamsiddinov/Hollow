using System;
using System.Collections;
using Hallow.Building;
using Hallow.Combat;
using Hallow.Core;
using Hallow.Enemies;
using Hallow.Net;
using Hallow.Player;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Hallow.Tests
{
    /// <summary>Host alone: lobby -> build -> wave 1 spawns -> a kill pays coins -> zombies attack the doors and windows.</summary>
    public class SmokeTest
    {
        static IEnumerator Until(Func<bool> condition, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!condition())
            {
                if (Time.realtimeSinceStartup > end) Assert.Fail("Timed out waiting for: " + what);
                yield return null;
            }
        }

        static IEnumerator HostToBuildPhase()
        {
            SceneManager.LoadScene(ConnectionManager.MenuScene);
            yield return Until(() => ConnectionManager.Instance != null, 20f, "main menu");
            Assert.IsTrue(ConnectionManager.Instance.Host(), "host failed to start");
            yield return Until(() => GameManager.Instance != null && GameManager.Instance.IsSpawned, 30f, "campus scene + GameManager");
            yield return Until(() => PlayerController.Local != null, 10f, "local player spawn");
            GameManager.Instance.StartGameRpc();
            yield return Until(() => GameManager.Instance.State.Value == GameState.Build, 5f, "build phase");
        }

        static IEnumerator ShutdownHost()
        {
            var nm = NetworkManager.Singleton;
            nm.Shutdown();
            yield return Until(() => !nm.ShutdownInProgress, 10f, "shutdown");
            Object.Destroy(nm.gameObject);
            yield return null;
        }

        /// <summary>Last wave cleared -> Victory; kills after the game is over pay nothing.</summary>
        [UnityTest]
        [Timeout(240000)]
        public IEnumerator ClearingLastWaveWins()
        {
            yield return HostToBuildPhase();
            var gm = GameManager.Instance;
            gm.ServerDebugSkipTo(gm.TotalWaves, 0);
            gm.ToggleReadyRpc();
            yield return Until(() => gm.State.Value == GameState.Combat, 5f, "combat phase");
            Assert.AreEqual(gm.TotalWaves, gm.Wave.Value, "last wave");

            Time.timeScale = 8f;
            try
            {
                // kill every zombie as soon as it appears until the wave is over
                yield return Until(() =>
                {
                    for (int i = ZombieAI.Active.Count - 1; i >= 0; i--)
                    {
                        var z = ZombieAI.Active[i];
                        if (z != null && z.IsAlive) z.GetComponent<Health>().ServerDamage(99999f, NetworkManager.ServerClientId);
                    }
                    return gm.State.Value != GameState.Combat;
                }, 200f, "last wave cleared");
            }
            finally
            {
                Time.timeScale = 1f;
            }
            Assert.AreEqual(GameState.Victory, gm.State.Value);
            Assert.Greater(CampusBuilding.Instance.Health.Hp.Value, 0f);

            int coins = gm.Coins.Value, kills = gm.Kills.Value;
            gm.ServerOnZombieKilled(gm.Config.Zombie(ZombieKind.Walker));
            Assert.AreEqual(coins, gm.Coins.Value, "no rewards after the game is over");
            Assert.AreEqual(kills, gm.Kills.Value);

            yield return ShutdownHost();
        }

        /// <summary>Menu "PLAY": private host, no lobby, a bot teammate (second body) that shoots zombies.</summary>
        [UnityTest]
        [Timeout(300000)]
        public IEnumerator SoloPlayHasBotTeammate()
        {
            SceneManager.LoadScene(ConnectionManager.MenuScene);
            yield return Until(() => ConnectionManager.Instance != null, 20f, "main menu");
            Assert.IsTrue(ConnectionManager.Instance.HostSolo(), "solo host failed to start");
            Assert.IsTrue(ConnectionManager.Solo);
            yield return Until(() => GameManager.Instance != null && GameManager.Instance.IsSpawned, 30f, "campus scene + GameManager");
            var gm = GameManager.Instance;
            yield return Until(() => gm.State.Value == GameState.Build, 5f, "build phase without a lobby");
            yield return Until(() => PlayerLife.All.Count == 2, 5f, "bot teammate");
            var bot = PlayerLife.All.Find(p => p.IsBot);
            Assert.IsNotNull(bot, "one of the two players is the bot");
            Assert.AreEqual(1, PlayerLife.HumanCount);
            Assert.IsNotNull(PlayerController.Local, "the human has the camera");
            Assert.IsFalse(PlayerController.Local.IsBot);
            var body = bot.GetComponent<PlayerVisual>().ActiveModel;
            Assert.IsNotNull(body, "bot body");
            Assert.IsTrue(body.activeInHierarchy);
            bool visible = false;
            foreach (var r in body.GetComponentsInChildren<Renderer>())
                if (r.enabled && r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) visible = true;
            Assert.IsTrue(visible, "the bot body is drawn, not shadow-only");

            int hits = PlayerWeapon.BotHits;
            gm.ToggleReadyRpc(); // the only human is ready -> combat
            yield return Until(() => gm.State.Value == GameState.Combat, 5f, "combat phase");
            Time.timeScale = 3f;
            try
            {
                yield return Until(() => PlayerWeapon.BotHits > hits + 3, 150f, "the bot shooting zombies");
                Debug.Log($"[Smoke] bot hits {PlayerWeapon.BotHits - hits}, kills {gm.Kills.Value}, bot at {bot.transform.position}");
            }
            finally
            {
                Time.timeScale = 1f;
            }
            yield return ShutdownHost();
            Assert.IsFalse(ConnectionManager.Solo);
        }

        [UnityTest]
        [Timeout(240000)]
        public IEnumerator HostPlaysFirstWave()
        {
            GameManager.BotTeammates = false; // exact coin / kill numbers below
            try
            {
                yield return HostPlaysFirstWaveBody();
            }
            finally
            {
                GameManager.BotTeammates = true;
            }
        }

        IEnumerator HostPlaysFirstWaveBody()
        {
            SceneManager.LoadScene(ConnectionManager.MenuScene);
            yield return Until(() => ConnectionManager.Instance != null, 20f, "main menu");
            Assert.IsTrue(ConnectionManager.Instance.Host(), "host failed to start");

            yield return Until(() => GameManager.Instance != null && GameManager.Instance.IsSpawned, 30f, "campus scene + GameManager");
            yield return Until(() => PlayerController.Local != null, 10f, "local player spawn");
            var gm = GameManager.Instance;
            Assert.AreEqual(GameState.Lobby, gm.State.Value);
            Assert.AreEqual(1, PlayerLife.All.Count);

            gm.StartGameRpc();
            yield return Until(() => gm.State.Value == GameState.Build, 5f, "build phase");
            int startCoins = gm.Coins.Value;
            Assert.AreEqual(gm.Config.startCoins, startCoins);

            gm.ToggleReadyRpc(); // one player ready = everyone ready
            yield return Until(() => gm.State.Value == GameState.Combat, 5f, "combat phase");
            Assert.AreEqual(1, gm.Wave.Value);

            Time.timeScale = 4f;
            try
            {
                yield return Until(() => ZombieAI.Active.Count > 0, 20f, "first zombie");
                var victim = ZombieAI.Active[0];
                Assert.IsTrue(victim.GetComponent<Health>().ServerDamage(9999f, NetworkManager.ServerClientId));
                yield return null;
                Assert.AreEqual(startCoins + victim.Def.reward, gm.Coins.Value, "kill reward");
                Assert.AreEqual(1, gm.Kills.Value);

                // the dead go for the doors and windows first: some breach must take damage
                Assert.Greater(Breach.Active.Count, 0, "breaches in the scene");
                yield return Until(() => Breach.Active.Exists(b => b.Health.Hp.Value < b.Health.MaxHp), 120f,
                    "zombies attacking a door or window");
                var hit = Breach.Active.Find(b => b.Health.Hp.Value < b.Health.MaxHp);
                Debug.Log($"[Smoke] breach {hit.DisplayName} hp {hit.Health.Hp.Value}/{hit.Health.MaxHp}, " +
                          $"generator {CampusBuilding.Instance.Health.Hp.Value}, zombies {ZombieAI.Active.Count}");
            }
            finally
            {
                Time.timeScale = 1f;
            }

            var nm = NetworkManager.Singleton;
            nm.Shutdown();
            yield return Until(() => !nm.ShutdownInProgress, 10f, "shutdown");
            Object.Destroy(nm.gameObject);
            yield return null;
        }
    }
}
