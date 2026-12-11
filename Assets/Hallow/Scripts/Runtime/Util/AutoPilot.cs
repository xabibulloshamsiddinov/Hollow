using System;
using System.Collections;
using System.Globalization;
using System.IO;
using Hallow.Core;
using Hallow.Enemies;
using Hallow.Net;
using Hallow.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Hallow.Util
{
    /// <summary>Command-line automation used for testing builds and taking screenshots.
    ///   -hw-host                 host a game at start
    ///   -hw-join IP              join a host
    ///   -hw-autostart N          (host) start the match once N players are in
    ///   -hw-bot                  the local player fights alone (aims, fires, builds, readies up)
    ///   -hw-shots DIR            save a screenshot every few seconds
    ///   -hw-shot-every SECONDS   screenshot interval (default 6)
    ///   -hw-quit SECONDS         quit after that many seconds
    ///   -hw-timescale X          speed the game up
    ///   -hw-solo                 single player like the menu "PLAY" button (bot teammate)
    ///   -hw-startwave N          host: the first combat phase is wave N (with extra coins)
    ///   -hw-menu-hover I         main menu: draw poster button I (0..3) as hovered
    ///   -hw-views                once in game: screenshots from fixed viewpoints around the campus
    ///   -hw-closeups             after each screenshot also one from a camera in front of a zombie
    ///   -hw-loopback             host listens on 127.0.0.1 only (no firewall prompt)
    ///   -hw-weapons              host, build phase: every weapon tier in first person and on the bot, and a
    ///                            machine gun turret on every balcony / roof mount (with a close-up)
    /// Writes "[HW] ..." status lines to the log every 2 seconds.</summary>
    public class AutoPilot : MonoBehaviour
    {
        public static AutoPilot Instance { get; private set; }

        bool host, solo, bot;
        string joinIp, shotDir;
        int autostart = 1;
        float quitAfter = -1f, timeScale = 1f, shotEvery = 6f;
        int shots;
        float fps = 60f;
        int builtForWave = -1;
        int readiedForWave = -1;
        float nextPath;
        bool closeups, views, viewsDone, weapons, weaponsDone;
        int startWave = 1;
        bool skipped;
        Camera closeCam;
        readonly int[] shownKinds = new int[4];
        UnityEngine.AI.NavMeshPath path; // created in Parse: Unity refuses it in a field initializer

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            bool any = false;
            foreach (var a in args)
                if (a.StartsWith("-hw-")) any = true;
            if (!any || Instance != null) return;
            var go = new GameObject("AutoPilot");
            DontDestroyOnLoad(go);
            go.AddComponent<AutoPilot>().Parse(args);
        }

        static float F(string s, float fallback) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

        void Parse(string[] args)
        {
            Instance = this;
            path = new UnityEngine.AI.NavMeshPath();
            for (int i = 0; i < args.Length; i++)
            {
                string next = i + 1 < args.Length ? args[i + 1] : "";
                switch (args[i])
                {
                    case "-hw-host": host = true; break;
                    case "-hw-solo": host = solo = true; break;
                    case "-hw-join": joinIp = next; break;
                    case "-hw-autostart": autostart = (int)F(next, 1); break;
                    case "-hw-bot": bot = true; break;
                    case "-hw-closeups": closeups = true; break;
                    case "-hw-views": views = true; break;
                    case "-hw-weapons": weapons = true; break;
                    case "-hw-menu-hover": Hallow.UI.MainMenuController.ForceHover = (int)F(next, -1); break;
                    case "-hw-startwave": startWave = (int)F(next, 1); break;
                    case "-hw-loopback": ConnectionManager.ListenAddress = "127.0.0.1"; break;
                    case "-hw-shots": shotDir = next; break;
                    case "-hw-quit": quitAfter = F(next, -1f); break;
                    case "-hw-timescale": timeScale = F(next, 1f); break;
                    case "-hw-shot-every": shotEvery = F(next, 6f); break;
                }
            }
            if (!string.IsNullOrEmpty(shotDir)) Directory.CreateDirectory(shotDir);
            Log($"autopilot host={host} join={joinIp} bot={bot} autostart={autostart} shots={shotDir} quit={quitAfter} ts={timeScale}");
        }

        static void Log(string s) => Debug.Log("[HW] " + s);

        IEnumerator Start()
        {
            if (timeScale > 0f && Math.Abs(timeScale - 1f) > 0.01f) Time.timeScale = timeScale;
            float t0 = Time.realtimeSinceStartup;
            while (ConnectionManager.Instance == null && Time.realtimeSinceStartup - t0 < 20f) yield return null;
            yield return new WaitForSecondsRealtime(1f);
            if (!string.IsNullOrEmpty(shotDir)) Shot("menu");
            var cm = ConnectionManager.Instance;
            if (cm != null)
            {
                if (solo) Log("solo started: " + cm.HostSolo());
                else if (host) Log("host started: " + cm.Host());
                else if (!string.IsNullOrEmpty(joinIp)) Log("join " + joinIp + ": " + cm.Join(joinIp));
            }
            StartCoroutine(Status());
            if (!string.IsNullOrEmpty(shotDir)) StartCoroutine(Shots());
        }

        IEnumerator Status()
        {
            while (true)
            {
                yield return new WaitForSecondsRealtime(2f);
                var gm = GameManager.Instance;
                bool live = gm != null && gm.IsSpawned;
                var b = CampusBuilding.Instance;
                var nm = NetworkManager.Singleton;
                string net = nm == null ? "none" : nm.IsHost ? "host" : nm.IsClient ? (nm.IsConnectedClient ? "client" : "connecting") : "off";
                Log($"t={Time.realtimeSinceStartup:0} net={net} state={(live ? gm.State.Value.ToString() : "-")} " +
                    $"wave={(live ? gm.Wave.Value : 0)} coins={(live ? gm.Coins.Value : 0)} kills={(live ? gm.Kills.Value : 0)} " +
                    $"building={(b != null ? b.Health.Hp.Value : -1f):0} zombies={ZombieAI.Active.Count} " +
                    $"players={PlayerLife.All.Count} structures={Hallow.Building.Structure.Active.Count} fps={fps:0}{BotStatus()}");
                if (quitAfter > 0f && Time.realtimeSinceStartup > quitAfter)
                {
                    Log("quit");
                    Application.Quit();
                }
            }
        }

        static string BotStatus()
        {
            foreach (var p in PlayerLife.All)
            {
                if (p == null || !p.IsBot) continue;
                var w = p.GetComponent<PlayerWeapon>();
                return $" bot=({(p.IsAlive ? "alive" : "dead")} hp={p.Health.Hp.Value:0} ammo={(w != null ? w.Ammo : 0)} " +
                       $"hits={PlayerWeapon.BotHits} pos={p.transform.position.x:0},{p.transform.position.z:0})";
            }
            return "";
        }

        IEnumerator Shots()
        {
            while (true)
            {
                yield return new WaitForSecondsRealtime(shotEvery);
                var gm = GameManager.Instance;
                string tag = gm != null && gm.IsSpawned ? $"{gm.State.Value}_w{gm.Wave.Value}" : "menu";
                Shot(tag);
                if (weapons && !weaponsDone && gm != null && gm.IsSpawned && gm.IsServer && gm.State.Value == GameState.Build)
                {
                    weaponsDone = true;
                    yield return WeaponShots();
                }
                if (views && !viewsDone && gm != null && gm.IsSpawned && gm.State.Value != GameState.Lobby)
                {
                    viewsDone = true;
                    yield return TakeViews();
                }
                if (closeups && gm != null && gm.IsSpawned && gm.State.Value == GameState.Combat)
                {
                    yield return null;
                    yield return null;
                    yield return CloseUp(tag);
                }
            }
        }

        void EnsureCloseCam()
        {
            if (closeCam != null) return;
            var go = new GameObject("AutoPilotCloseUpCam");
            DontDestroyOnLoad(go);
            closeCam = go.AddComponent<Camera>();
            closeCam.depth = 90f;
            closeCam.nearClipPlane = 0.05f;
            closeCam.farClipPlane = 600f;
            closeCam.fieldOfView = 45f;
            var data = go.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            closeCam.enabled = false;
        }

        static readonly (Vector3 pos, Vector3 look, string name)[] Views =
        {
            (new Vector3(0f, 1.7f, -40f), new Vector3(0f, 8f, -14f), "entrance"),
            (new Vector3(-17f, 1.8f, -34f), new Vector3(2f, 4f, -14f), "plaza"),
            (new Vector3(2f, 1.7f, 66f), new Vector3(0f, 6f, 14f), "north_gate"),
            (new Vector3(54f, 1.8f, -22f), new Vector3(42f, 1.2f, -9f), "police"),
            (new Vector3(-24f, 1.8f, -30f), new Vector3(-36f, 1f, -44f), "car_park"),
            (new Vector3(-26f, 1.7f, 2f), new Vector3(-75f, 2f, 0f), "west_road"),
            (new Vector3(52f, 26f, -62f), new Vector3(0f, 6f, 0f), "overview"),
            (new Vector3(10f, 30f, 40f), new Vector3(-2f, 8f, 0f), "overview_back"),
            (new Vector3(40f, 1.8f, -6f), new Vector3(24f, 6f, 0f), "east_side"),
            (new Vector3(8f, 1.7f, 32f), new Vector3(0f, 7f, 14f), "back"),
            // inside the university
            (new Vector3(-8f, 1.7f, -12f), new Vector3(0f, 5f, -3.75f), "lobby_tree"),
            (new Vector3(7f, 1.7f, -10.5f), new Vector3(-1f, 13f, 1f), "atrium_up"),
            (new Vector3(2.5f, 1.9f, 7.1f), new Vector3(0f, 1f, 10.4f), "generator"),
            (new Vector3(15.5f, 1.7f, 9.8f), new Vector3(22f, 2.6f, 11.5f), "stairs"),
            (new Vector3(-9f, 9.85f, -11f), new Vector3(6f, 8.5f, 2f), "gallery_3"),
            (new Vector3(-9f, 5.85f, 8f), new Vector3(-6f, 5f, 13f), "armory"),
            (new Vector3(-18f, 17.9f, -8f), new Vector3(16f, 16.6f, 11f), "roof"),
            (new Vector3(36f, 2.2f, -2f), new Vector3(26.5f, 7f, 9f), "outside_stair"),
            (new Vector3(11f, 5.85f, -10.5f), new Vector3(11f, 5.2f, 3f), "gallery_2_side"),
            (new Vector3(-8f, 13.85f, 5f), new Vector3(8f, 13f, 5.5f), "gallery_4_north"),
            (new Vector3(23f, 17.9f, 3f), new Vector3(0f, 16.5f, -6f), "roof_from_stair"),
        };

        /// <summary>Host: each weapon tier in first person (the screen) and on the bot teammate (a camera beside it),
        /// then a turret on every mount and a close-up of one.</summary>
        IEnumerator WeaponShots()
        {
            EnsureCloseCam();
            for (int t = 0; t < PlayerWeapon.Tiers.Length; t++)
            {
                foreach (var p in PlayerLife.All)
                    if (p != null)
                        p.GetComponent<PlayerWeapon>()?.Hold(t);
                yield return new WaitForSecondsRealtime(1.2f);
                Shot($"weapon{t}_fp");
                PlayerWeapon.ForceAim = true;
                yield return new WaitForSecondsRealtime(0.9f);
                Shot($"weapon{t}_aim");
                PlayerWeapon.ForceAim = false;
                yield return new WaitForSecondsRealtime(0.5f);
                PlayerLife botLife = null;
                foreach (var p in PlayerLife.All)
                    if (p != null && p.IsBot)
                        botLife = p;
                if (botLife == null) continue;
                var bt = botLife.transform;
                Vector3 pos = bt.position + bt.forward * 1.5f + bt.right * 0.9f + Vector3.up * 1.55f;
                closeCam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(bt.position + Vector3.up * 1.2f - pos));
                closeCam.enabled = true;
                yield return null;
                yield return null;
                Shot($"weapon{t}_3p");
                closeCam.enabled = false;
            }
            var mounts = FindObjectsByType<Hallow.Building.TurretMount>(FindObjectsSortMode.None);
            Hallow.Building.Structure first = null;
            foreach (var m in mounts)
            {
                var s = m.ServerPlace();
                if (first == null && s != null) first = s;
            }
            Log($"weapons: {PlayerWeapon.Tiers.Length} tiers shown, turrets placed on {mounts.Length} mounts");
            if (first == null) yield break;
            yield return new WaitForSecondsRealtime(1.5f);
            var ft = first.transform;
            Vector3 cpos = ft.position + ft.forward * 2.4f + ft.right * 1.6f + Vector3.up * 1.7f;
            closeCam.transform.SetPositionAndRotation(cpos, Quaternion.LookRotation(ft.position + Vector3.up * 1f - cpos));
            closeCam.enabled = true;
            yield return null;
            yield return null;
            Shot("turret_closeup");
            closeCam.enabled = false;
        }

        /// <summary>Screenshots from fixed viewpoints around the campus (for judging the look).</summary>
        IEnumerator TakeViews()
        {
            EnsureCloseCam();
            closeCam.fieldOfView = 60f;
            foreach (var v in Views)
            {
                closeCam.transform.SetPositionAndRotation(v.pos, Quaternion.LookRotation(v.look - v.pos));
                closeCam.enabled = true;
                yield return null;
                yield return null;
                Shot("view_" + v.name);
                yield return new WaitForEndOfFrame();
                yield return null;
            }
            closeCam.enabled = false;
            closeCam.fieldOfView = 45f;
        }

        /// <summary>One extra screenshot from a camera placed in front of a zombie, cycling the zombie kinds,
        /// so models, materials and animations can be checked up close.</summary>
        IEnumerator CloseUp(string tag)
        {
            ZombieAI pick = null;
            int bestScore = int.MaxValue;
            foreach (var z in ZombieAI.Active)
            {
                if (z == null || z.Def == null || !z.gameObject.activeInHierarchy) continue;
                int score = shownKinds[(int)z.Def.kind] * 2 + (z.IsAlive ? 0 : 1);
                if (score < bestScore)
                {
                    bestScore = score;
                    pick = z;
                }
            }
            if (pick == null) yield break;
            shownKinds[(int)pick.Def.kind]++;

            var renderers = pick.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) yield break;
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            float h = Mathf.Max(1f, b.size.y);
            Vector3 fwd = pick.transform.forward;
            Vector3 pos = b.center + fwd * (h * 1.25f + 0.8f) + pick.transform.right * (h * 0.35f) + Vector3.up * (h * 0.15f);

            EnsureCloseCam();
            closeCam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(b.center - pos));
            closeCam.enabled = true;
            yield return null;
            Shot($"{tag}_{pick.Def.kind}{(pick.IsAlive ? "" : "_dead")}");
            yield return new WaitForEndOfFrame();
            yield return null;
            closeCam.enabled = false;
        }

        void Shot(string tag)
        {
            if (shots >= 60) return;
            string path = Path.Combine(shotDir, $"shot_{shots:00}_{tag}.png");
            ScreenCapture.CaptureScreenshot(path);
            shots++;
            Log("screenshot " + path);
        }

        void Update()
        {
            fps = Mathf.Lerp(fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-4f), 0.05f);
            var gm = GameManager.Instance;
            if (gm == null || !gm.IsSpawned) return;
            var nm = NetworkManager.Singleton;

            if (host && nm != null && nm.IsServer && gm.State.Value == GameState.Lobby && PlayerLife.HumanCount >= autostart)
            {
                Log("autostart");
                gm.StartGameRpc();
            }
            if (host && !skipped && startWave > 1 && nm != null && nm.IsServer && gm.State.Value == GameState.Build)
            {
                skipped = true;
                gm.ServerDebugSkipTo(startWave, 120 * (startWave - 1));
                Log($"start at wave {startWave}");
            }
            if (!bot) return;
            var pc = PlayerController.Local;
            if (pc == null) return;
            PlayerWeapon.AutoFire = true;

            if (gm.State.Value == GameState.Build)
            {
                int upcoming = gm.Wave.Value + 1;
                var builder = pc.GetComponent<BuildController>();
                if (builtForWave != upcoming && builder != null)
                {
                    var kind = (upcoming % 3) switch
                    {
                        1 => BuildKind.MgTurret,
                        2 => BuildKind.Barricade,
                        _ => BuildKind.Cannon,
                    };
                    var def = builder.Def(kind);
                    if (def != null && gm.Coins.Value >= def.cost)
                        Log($"bot build {kind}: {builder.TryPlaceInFront(kind, 4f + upcoming % 4)}");
                    builtForWave = upcoming;
                }
                if (readiedForWave != upcoming && nm != null && !gm.Ready.Contains(nm.LocalClientId))
                {
                    readiedForWave = upcoming;
                    gm.ToggleReadyRpc();
                }
                return;
            }

            if (gm.State.Value != GameState.Combat)
            {
                PlayerController.BotMove = Vector2.zero;
                return;
            }

            ZombieAI best = null;
            float bestD = float.MaxValue;
            foreach (var z in ZombieAI.Active)
            {
                if (z == null || !z.IsAlive) continue;
                float d = (z.transform.position - pc.transform.position).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = z;
                }
            }
            var weapon = pc.GetComponent<PlayerWeapon>();
            if (best == null)
            {
                PlayerController.BotMove = Vector2.zero;
                if (weapon != null && weapon.Ammo < 30) weapon.RequestReload();
                return;
            }

            Vector3 me = pc.transform.position;
            Vector3 aim = best.transform.position + Vector3.up * 1.2f;
            bool seen = !Physics.Linecast(me + Vector3.up * 1.6f, aim, Layers.Mask(Layers.Environment, Layers.Building),
                QueryTriggerInteraction.Ignore);
            float dist = Mathf.Sqrt(bestD);

            // walk along the navmesh towards the zombie until it is in clear view at a fair range
            Vector3 dir = Vector3.zero;
            if (!seen || dist > 14f)
            {
                if (Time.time >= nextPath)
                {
                    nextPath = Time.time + 0.5f;
                    if (UnityEngine.AI.NavMesh.SamplePosition(me, out var a, 3f, UnityEngine.AI.NavMesh.AllAreas) &&
                        UnityEngine.AI.NavMesh.SamplePosition(best.transform.position, out var b, 3f, UnityEngine.AI.NavMesh.AllAreas))
                        UnityEngine.AI.NavMesh.CalculatePath(a.position, b.position, UnityEngine.AI.NavMesh.AllAreas, path);
                }
                var corners = path.corners;
                for (int i = 0; i < corners.Length; i++)
                {
                    Vector3 c = corners[i] - me;
                    c.y = 0f;
                    if (c.sqrMagnitude < 1.5f * 1.5f) continue;
                    dir = c.normalized;
                    break;
                }
                if (dir == Vector3.zero)
                {
                    dir = best.transform.position - me;
                    dir.y = 0f;
                    dir.Normalize();
                }
            }
            else if (dist < 7f)
            {
                dir = me - best.transform.position; // too close: back off
                dir.y = 0f;
                dir.Normalize();
            }

            // look where we walk until the zombie is visible, then aim at it
            Vector3 look = seen && dist < 30f ? aim : me + Vector3.up * 1.6f + (dir == Vector3.zero ? pc.transform.forward : dir) * 10f;
            pc.LookAt(look);
            PlayerController.BotMove = new Vector2(Vector3.Dot(dir, pc.transform.right), Vector3.Dot(dir, pc.transform.forward));
            if (weapon != null && !seen && weapon.Ammo < 12) weapon.RequestReload();
        }
    }
}
