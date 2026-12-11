using System.Collections.Generic;
using Hallow.Building;
using Hallow.Core;
using Hallow.Net;
using Hallow.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Hallow.UI
{
    /// <summary>In-game HUD, lobby, build bar, pause and end screens (Campus scene).</summary>
    [RequireComponent(typeof(UIDocument))]
    public class HudController : MonoBehaviour
    {
        [SerializeField] StyleSheet styleSheet;

        // hud
        VisualElement hud, hpFill, buildingFill, toasts, hitmarker, damageFlash, buildBar, crosshair;
        Label waveLabel, phaseLabel, coinsLabel, hpLabel, ammoLabel, buildingLabel, hintLabel, buildHint, promptLabel, gearLabel;
        readonly List<(VisualElement slot, Label text, BuildKind kind)> slots = new();
        // screens
        VisualElement lobby, pause, pauseMain, pauseSettings, end, death;
        Label lobbyPlayers, lobbyIps, lobbyWait, endTitle, endText, deathLabel;
        Button startButton;

        bool paused;
        GameManager subscribedGm;
        PlayerWeapon subscribedWeapon;
        float hitUntil, flashUntil, lastHp = -1f;
        readonly List<(Label label, float until)> toastItems = new();

        void OnEnable()
        {
            HallowInput.Ensure();
            HallowInput.UiOpen = false;
            Build();
        }

        void OnDisable()
        {
            if (subscribedGm != null) subscribedGm.Announced -= Toast;
            if (subscribedWeapon != null) subscribedWeapon.LocalHit -= OnHit;
            subscribedGm = null;
            subscribedWeapon = null;
        }

        // ------------------------------------------------------------------ build

        void Build()
        {
            var root = Ui.Root(GetComponent<UIDocument>(), styleSheet);

            hud = Ui.Box(root);
            hud.style.position = Position.Absolute;
            hud.style.left = 0; hud.style.right = 0; hud.style.top = 0; hud.style.bottom = 0;
            hud.pickingMode = PickingMode.Ignore;

            damageFlash = Ui.Box(hud);
            damageFlash.style.position = Position.Absolute;
            damageFlash.style.left = 0; damageFlash.style.right = 0; damageFlash.style.top = 0; damageFlash.style.bottom = 0;
            damageFlash.style.backgroundColor = new Color(0.7f, 0.05f, 0.02f, 1f);
            damageFlash.style.opacity = 0f;
            damageFlash.pickingMode = PickingMode.Ignore;

            BuildScope();
            crosshair = Ui.Box(hud, "crosshair");
            hitmarker = Ui.Box(hud, "hitmarker");

            // "[E] ..." prompt under the crosshair
            var promptRow = Ui.Box(hud);
            promptRow.style.position = Position.Absolute;
            promptRow.style.top = new Length(56, LengthUnit.Percent);
            promptRow.style.left = 0;
            promptRow.style.right = 0;
            promptRow.style.alignItems = Align.Center;
            promptRow.pickingMode = PickingMode.Ignore;
            promptLabel = Ui.Text(promptRow, "", "hint");
            promptLabel.style.fontSize = 18;
            promptLabel.style.backgroundColor = new Color(0.02f, 0.03f, 0.04f, 0.72f);
            promptLabel.style.paddingLeft = 12;
            promptLabel.style.paddingRight = 12;
            promptLabel.style.paddingTop = 5;
            promptLabel.style.paddingBottom = 5;
            promptLabel.style.borderTopLeftRadius = promptLabel.style.borderTopRightRadius =
                promptLabel.style.borderBottomLeftRadius = promptLabel.style.borderBottomRightRadius = 6;

            // top centre: wave, phase, building health
            var top = Ui.Box(hud, "panel");
            top.style.position = Position.Absolute;
            top.style.top = 12;
            top.style.left = Length.Percent(50);
            top.style.width = 460;
            top.style.marginLeft = -230;
            top.style.alignItems = Align.Center;
            var row = Ui.Box(top);
            row.style.flexDirection = FlexDirection.Row;
            row.style.justifyContent = Justify.SpaceBetween;
            row.style.width = Length.Percent(100);
            waveLabel = Ui.Text(row, "Lobbi", "title");
            waveLabel.style.marginBottom = 2;
            phaseLabel = Ui.Text(row, "", "title");
            phaseLabel.style.marginBottom = 2;
            buildingLabel = Ui.Text(top, "Generator", "small");
            buildingLabel.style.alignSelf = Align.FlexStart;
            var bbar = Ui.Bar(top, "bar-fill--building", out buildingFill);
            bbar.style.width = Length.Percent(100);

            // top right: coins
            var coins = Ui.Box(hud, "panel");
            coins.style.position = Position.Absolute;
            coins.style.top = 12;
            coins.style.right = 12;
            coinsLabel = Ui.Text(coins, "Tanga: 0", "title");
            coinsLabel.style.marginBottom = 0;

            // bottom left: health
            var hp = Ui.Box(hud, "panel");
            hp.style.position = Position.Absolute;
            hp.style.left = 16;
            hp.style.bottom = 16;
            hp.style.width = 300;
            hpLabel = Ui.Text(hp, "Sog'liq 100", "label");
            var hbar = Ui.Bar(hp, "bar-fill--hp", out hpFill);
            hbar.style.height = 18;

            // bottom right: ammo
            var ammo = Ui.Box(hud, "panel");
            ammo.style.position = Position.Absolute;
            ammo.style.right = 16;
            ammo.style.bottom = 16;
            gearLabel = Ui.Text(ammo, "Miltiq", "small");
            gearLabel.style.unityTextAlign = TextAnchor.MiddleRight;
            ammoLabel = Ui.Text(ammo, "30 / 30", "title");
            ammoLabel.style.marginBottom = 0;
            ammoLabel.style.unityTextAlign = TextAnchor.MiddleRight;

            // bottom centre: hint + build bar
            var bottom = Ui.Box(hud);
            bottom.style.position = Position.Absolute;
            bottom.style.bottom = 16;
            bottom.style.left = 0;
            bottom.style.right = 0;
            bottom.style.alignItems = Align.Center;
            bottom.pickingMode = PickingMode.Ignore;
            buildHint = Ui.Text(bottom, "", "hint");
            buildHint.style.marginBottom = 6;
            buildBar = Ui.Box(bottom);
            buildBar.style.flexDirection = FlexDirection.Row;
            buildBar.style.marginBottom = 8;
            foreach (BuildKind k in new[] { BuildKind.MgTurret, BuildKind.Cannon, BuildKind.Barricade })
            {
                var s = Ui.Box(buildBar, "slot");
                var t = Ui.Text(s, k.ToString(), "label");
                t.style.whiteSpace = WhiteSpace.Normal;
                t.style.unityTextAlign = TextAnchor.MiddleCenter;
                slots.Add((s, t, k));
            }
            hintLabel = Ui.Text(bottom, "", "hint");

            BuildLobby(root);
            BuildDeath(root);
            BuildPause(root);
            BuildEnd(root);

            // toasts float above every screen
            toasts = Ui.Box(root);
            toasts.style.position = Position.Absolute;
            toasts.style.top = 120;
            toasts.style.left = 0;
            toasts.style.right = 0;
            toasts.style.alignItems = Align.Center;
            toasts.pickingMode = PickingMode.Ignore;
        }

        void BuildLobby(VisualElement root)
        {
            lobby = Ui.Box(root, "overlay");
            var p = Ui.Box(lobby, "panel");
            p.style.width = 520;
            Ui.Text(p, "Lobbi", "title");
            lobbyPlayers = Ui.Text(p, "", "label");
            lobbyPlayers.style.marginBottom = 8;
            lobbyIps = Ui.Text(p, "", "small");
            lobbyIps.style.marginBottom = 12;
            startButton = Ui.Btn(p, "O'yinni boshlash", StartGame, true);
            lobbyWait = Ui.Text(p, "Host o'yinni boshlashini kuting...", "label", "warn");
            Ui.Btn(p, "Bosh menyu", () => ConnectionManager.Instance?.ReturnToMenu());
            Ui.Text(p, "Vazifa: Millat Umidi universiteti binosini 10 to'lqin davomida himoya qiling. " +
                       "Zombilarni o'ldirib tanga yig'ing va turret, to'p, barrikada quring.", "small").style.whiteSpace =
                WhiteSpace.Normal;
        }

        void BuildDeath(VisualElement root)
        {
            death = Ui.Box(root, "overlay");
            death.pickingMode = PickingMode.Ignore;
            death.style.backgroundColor = new Color(0.25f, 0f, 0f, 0.35f);
            deathLabel = Ui.Text(death, "", "big-title");
            deathLabel.style.fontSize = 40;
        }

        void BuildPause(VisualElement root)
        {
            pause = Ui.Box(root, "overlay");
            pauseMain = Ui.Box(pause, "panel");
            pauseMain.style.width = 380;
            Ui.Text(pauseMain, "Pauza", "title");
            Ui.Text(pauseMain, "Tarmoq o'yini to'xtamaydi.", "small").style.marginBottom = 8;
            Ui.Btn(pauseMain, "Davom etish", () => SetPaused(false), true);
            Ui.Btn(pauseMain, "Sozlamalar", () =>
            {
                Ui.Show(pauseMain, false);
                Ui.Show(pauseSettings, true);
            });
            Ui.Btn(pauseMain, "Bosh menyu", () => ConnectionManager.Instance?.ReturnToMenu());
            Ui.Btn(pauseMain, "O'yindan chiqish", Quit);
            pauseSettings = Ui.Box(pause);
            SettingsPanel.Build(pauseSettings, () =>
            {
                Ui.Show(pauseSettings, false);
                Ui.Show(pauseMain, true);
            });
            Ui.Show(pauseSettings, false);
            Ui.Show(pause, false);
        }

        void BuildEnd(VisualElement root)
        {
            end = Ui.Box(root, "overlay");
            var p = Ui.Box(end, "panel");
            p.style.width = 520;
            p.style.alignItems = Align.Center;
            endTitle = Ui.Text(p, "", "big-title");
            endText = Ui.Text(p, "", "label");
            endText.style.marginBottom = 14;
            endText.style.whiteSpace = WhiteSpace.Normal;
            endText.style.unityTextAlign = TextAnchor.MiddleCenter;
            var b = Ui.Btn(p, "Bosh menyu", () => ConnectionManager.Instance?.ReturnToMenu(), true);
            b.style.width = 260;
            Ui.Show(end, false);
        }

        // ------------------------------------------------------------------ update

        void Update()
        {
            var gm = GameManager.Instance;
            bool ready = gm != null && gm.IsSpawned;
            Subscribe(gm);

            GameState state = ready ? gm.State.Value : GameState.Lobby;
            bool ended = state == GameState.Victory || state == GameState.Defeat;
            bool inLobby = state == GameState.Lobby;

            if (!ended && !inLobby && HallowInput.Pause != null && HallowInput.Pause.WasPressedThisFrame()) SetPaused(!paused);
            if (ended && paused) SetPaused(false);

            bool uiOpen = paused || ended || inLobby;
            if (HallowInput.UiOpen != uiOpen)
            {
                HallowInput.UiOpen = uiOpen;
                HallowInput.LockCursor(!uiOpen);
            }
            if (!uiOpen && UnityEngine.Cursor.lockState != CursorLockMode.Locked && Mouse.current != null &&
                Mouse.current.leftButton.wasPressedThisFrame)
                HallowInput.LockCursor(true);

            Ui.Show(lobby, inLobby);
            Ui.Show(end, ended);
            Ui.Show(hud, !inLobby);
            if (!ready) return;

            if (inLobby) UpdateLobby(gm);
            if (ended) UpdateEnd(gm, state);
            UpdateHud(gm, state);
            UpdateToasts();
        }

        void Subscribe(GameManager gm)
        {
            if (gm != subscribedGm)
            {
                if (subscribedGm != null) subscribedGm.Announced -= Toast;
                subscribedGm = gm;
                if (gm != null) gm.Announced += Toast;
            }
            var pc = PlayerController.Local;
            var w = pc != null ? pc.GetComponent<PlayerWeapon>() : null;
            if (w != subscribedWeapon)
            {
                if (subscribedWeapon != null) subscribedWeapon.LocalHit -= OnHit;
                subscribedWeapon = w;
                if (w != null) w.LocalHit += OnHit;
            }
        }

        void UpdateLobby(GameManager gm)
        {
            var nm = NetworkManager.Singleton;
            bool host = nm != null && nm.IsServer;
            int count = PlayerLife.HumanCount;
            lobbyPlayers.text = $"1-o'yinchi: {(count >= 1 ? "ulangan" : "kutilmoqda")}\n" +
                                $"2-o'yinchi: {(count >= 2 ? "ulangan" : "kutilmoqda...  (yolg'iz boshlasangiz, sherigingiz bot bo'ladi)")}";
            lobbyIps.text = host
                ? $"Do'stingiz shu manzilga ulansin: {string.Join(", ", ConnectionManager.LocalAddresses())}  (port {ConnectionManager.Port})"
                : "Hostga ulandingiz.";
            Ui.Show(startButton, host);
            Ui.Show(lobbyWait, !host);
            if (host && HallowInput.StartGame != null && HallowInput.StartGame.WasPressedThisFrame()) StartGame();
        }

        void StartGame()
        {
            var gm = GameManager.Instance;
            if (gm != null && gm.IsSpawned && gm.State.Value == GameState.Lobby) gm.StartGameRpc();
        }

        void UpdateEnd(GameManager gm, GameState state)
        {
            bool win = state == GameState.Victory;
            endTitle.text = win ? "G'ALABA!" : "MAG'LUBIYAT";
            endTitle.style.color = win ? new Color(0.6f, 0.92f, 0.45f) : new Color(0.93f, 0.33f, 0.25f);
            endText.text = (win
                               ? "Millat Umidi universiteti himoya qilindi!"
                               : "Generator yo'q qilindi: universitet zombilar qo'liga o'tdi.") +
                           $"\nTo'lqin: {gm.Wave.Value} / {gm.TotalWaves}    O'ldirilgan zombilar: {gm.Kills.Value}";
        }

        void UpdateHud(GameManager gm, GameState state)
        {
            int total = gm.TotalWaves;
            switch (state)
            {
                case GameState.Build:
                    waveLabel.text = $"To'lqin {gm.Wave.Value + 1} / {total}";
                    phaseLabel.text = $"Qurish {Ui.Clock(gm.PhaseRemaining)}";
                    break;
                case GameState.Combat:
                    waveLabel.text = $"To'lqin {gm.Wave.Value} / {total}";
                    phaseLabel.text = $"Zombilar: {gm.ZombiesLeft.Value}";
                    break;
                default:
                    waveLabel.text = $"To'lqin {gm.Wave.Value} / {total}";
                    phaseLabel.text = "";
                    break;
            }
            coinsLabel.text = $"Tanga: {gm.Coins.Value}";

            var building = CampusBuilding.Instance;
            if (building != null)
            {
                Ui.SetFill(buildingFill, building.Health.Fraction);
                int intact = 0;
                foreach (var b in Breach.Active)
                    if (b != null && !b.IsOpen) intact++;
                buildingLabel.text = $"Generator   {Mathf.CeilToInt(building.Health.Hp.Value)} / {building.Health.MaxHp:0}" +
                                     $"      Eshik/derazalar: {intact}/{Breach.Active.Count}" +
                                     (building.Powered.Value ? "      Chiroqlar yoniq" : "");
            }

            var pc = PlayerController.Local;
            var life = pc != null ? pc.GetComponent<PlayerLife>() : null;
            var weapon = pc != null ? pc.GetComponent<PlayerWeapon>() : null;
            var builder = pc != null ? pc.GetComponent<BuildController>() : null;

            if (life != null)
            {
                float hp = life.Health.Hp.Value;
                Ui.SetFill(hpFill, life.Health.Fraction);
                hpLabel.text = $"Sog'liq {Mathf.CeilToInt(hp)}";
                if (lastHp >= 0f && hp < lastHp - 0.5f) flashUntil = Time.time + 0.25f;
                lastHp = hp;
                bool dead = life.Dead.Value;
                Ui.Show(death, dead);
                if (dead) deathLabel.text = $"Siz yiqildingiz!\nQaytish: {Mathf.CeilToInt(life.RespawnRemaining)}";
            }
            else Ui.Show(death, false);

            damageFlash.style.opacity = Time.time < flashUntil ? 0.28f * (flashUntil - Time.time) / 0.25f : 0f;
            hitmarker.style.opacity = Time.time < hitUntil ? 1f : 0f;

            if (weapon != null)
            {
                ammoLabel.text = weapon.Reloading ? "O'qlanmoqda..." : $"{weapon.Ammo} / {weapon.Magazine}";
                gearLabel.text = $"{weapon.WeaponName}   ·   [Q] almashtirish   ·   Granata: {weapon.Grenades.Value}";
            }

            var use = PlayerInteractor.Local;
            string prompt = use != null && use.Focus != null && !string.IsNullOrEmpty(use.PromptText)
                ? use.PromptCost > 0
                    ? $"[E]  {use.PromptText}  —  {use.PromptCost} tanga"
                    : $"[E]  {use.PromptText}"
                : "";
            promptLabel.text = prompt;
            promptLabel.style.color = use != null && use.PromptCost > gm.Coins.Value ? new Color(1f, 0.45f, 0.4f) : new Color(1f, 0.93f, 0.75f);
            Ui.Show(promptLabel, prompt.Length > 0);

            bool building_ = builder != null && builder.Active;
            Ui.Show(buildBar, building_);
            bool scoped = weapon != null && weapon.Scoped && !building_;
            Ui.Show(crosshair, !building_ && !scoped);
            ShowScope(scoped);
            if (building_)
            {
                foreach (var (slot, text, kind) in slots)
                {
                    var def = builder.Def(kind);
                    int n = (int)kind + 1;
                    text.text = def != null ? $"{n}  {def.displayName}\n{def.cost} tanga" : $"{n}  ?";
                    slot.EnableInClassList("slot--selected", kind == builder.Selected);
                    slot.EnableInClassList("slot--poor", def != null && gm.Coins.Value < def.cost);
                }
                buildHint.text = builder.GhostOk
                    ? "Chap tugma: qurish · Q/E: burish · O'ng tugma / B: chiqish"
                    : builder.GhostReason;
                Ui.Show(buildHint, true);
            }
            else Ui.Show(buildHint, false);

            string hint = "";
            if (state == GameState.Build)
            {
                int players = PlayerLife.HumanCount;
                ulong me = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0;
                bool meReady = gm.Ready.Contains(me);
                hint = $"F: {(meReady ? "tayyor emasman" : "tayyorman")} ({gm.Ready.Count}/{players})   ·   B: qurish   ·   E: ta'mirlash / kuchaytirish   ·   G: granata";
            }
            else if (state == GameState.Combat && !building_) hint = "B: qurish   ·   R: o'q joylash   ·   E: ishlatish   ·   G: granata";
            hintLabel.text = hint;
            Ui.Show(hintLabel, hint.Length > 0);

            if (state == GameState.Build && HallowInput.Pressed(HallowInput.Ready)) gm.ToggleReadyRpc();
        }

        // ------------------------------------------------------------------ toasts and markers

        void Toast(string text)
        {
            if (string.IsNullOrEmpty(text) || toasts == null) return;
            var l = Ui.Text(toasts, text, "toast");
            l.pickingMode = PickingMode.Ignore;
            toastItems.Add((l, Time.time + 4f));
            while (toastItems.Count > 4)
            {
                toastItems[0].label.RemoveFromHierarchy();
                toastItems.RemoveAt(0);
            }
        }

        void UpdateToasts()
        {
            for (int i = toastItems.Count - 1; i >= 0; i--)
            {
                var (label, until) = toastItems[i];
                float left = until - Time.time;
                if (left <= 0f)
                {
                    label.RemoveFromHierarchy();
                    toastItems.RemoveAt(i);
                    continue;
                }
                label.style.opacity = Mathf.Clamp01(left / 0.6f);
            }
        }

        void OnHit(bool head)
        {
            hitUntil = Time.time + (head ? 0.18f : 0.1f);
            hitmarker.style.borderTopColor = hitmarker.style.borderBottomColor = hitmarker.style.borderLeftColor =
                hitmarker.style.borderRightColor = head ? new Color(1f, 0.85f, 0.2f) : new Color(1f, 0.3f, 0.24f);
        }

        void SetPaused(bool on)
        {
            paused = on;
            Ui.Show(pause, on);
            Ui.Show(pauseSettings, false);
            Ui.Show(pauseMain, true);
        }

        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    
        // ------------------------------------------------------------ sniper scope

        VisualElement scope, scopeRing;
        float scopeSize = -1f;

        static VisualElement Abs(VisualElement parent, Color c)
        {
            var e = Ui.Box(parent);
            e.style.position = Position.Absolute;
            e.style.backgroundColor = c;
            e.pickingMode = PickingMode.Ignore;
            return e;
        }

        /// <summary>Black screen with a round window and a reticle, shown while aiming the sniper rifle.</summary>
        void BuildScope()
        {
            scope = Abs(hud, Color.clear);
            scope.style.left = 0; scope.style.right = 0; scope.style.top = 0; scope.style.bottom = 0;
            scope.style.overflow = Overflow.Hidden;
            scopeRing = Abs(scope, Color.clear);
            var ink = new Color(0.02f, 0.02f, 0.02f, 0.95f);
            // reticle: thick outer posts and thin centre lines
            var h = Abs(scope, ink);
            h.style.left = new Length(20, LengthUnit.Percent); h.style.right = new Length(20, LengthUnit.Percent);
            h.style.top = new Length(50, LengthUnit.Percent); h.style.height = 2; h.style.marginTop = -1;
            var v = Abs(scope, ink);
            v.style.top = new Length(10, LengthUnit.Percent); v.style.bottom = new Length(10, LengthUnit.Percent);
            v.style.left = new Length(50, LengthUnit.Percent); v.style.width = 2; v.style.marginLeft = -1;
            foreach (var (l, r) in new[] { (0f, 62f), (62f, 0f) })
            {
                var post = Abs(scope, ink);
                post.style.left = new Length(l == 0f ? 20 : 58, LengthUnit.Percent);
                post.style.width = new Length(22 - 0, LengthUnit.Percent);
                post.style.top = new Length(50, LengthUnit.Percent); post.style.height = 7; post.style.marginTop = -3.5f;
            }
            var post2 = Abs(scope, ink);
            post2.style.top = new Length(62, LengthUnit.Percent); post2.style.bottom = new Length(10, LengthUnit.Percent);
            post2.style.left = new Length(50, LengthUnit.Percent); post2.style.width = 7; post2.style.marginLeft = -3.5f;
            var dot = Abs(scope, new Color(1f, 0.15f, 0.1f, 0.95f));
            dot.style.left = new Length(50, LengthUnit.Percent); dot.style.top = new Length(50, LengthUnit.Percent);
            dot.style.width = 4; dot.style.height = 4; dot.style.marginLeft = -2; dot.style.marginTop = -2;
            SetRadius(dot, 2f);
            scope.style.display = DisplayStyle.None;
        }

        static void SetRadius(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = r; e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = r; e.style.borderBottomRightRadius = r;
        }

        void ShowScope(bool on)
        {
            scope.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (!on) return;
            float hgt = hud.layout.height;
            if (float.IsNaN(hgt) || hgt < 10f) return;
            float d = hgt * 0.92f;
            if (Mathf.Abs(d - scopeSize) < 0.5f) return;
            scopeSize = d;
            // a ring with a huge black border: everything outside the round lens is black
            const float b = 4000f;
            float outer = d + 2f * b;
            var st = scopeRing.style;
            st.width = outer; st.height = outer;
            st.left = new Length(50, LengthUnit.Percent); st.top = new Length(50, LengthUnit.Percent);
            st.marginLeft = -outer * 0.5f; st.marginTop = -outer * 0.5f;
            var black = new Color(0f, 0f, 0f, 1f);
            st.borderLeftColor = black; st.borderRightColor = black; st.borderTopColor = black; st.borderBottomColor = black;
            st.borderLeftWidth = b; st.borderRightWidth = b; st.borderTopWidth = b; st.borderBottomWidth = b;
            SetRadius(scopeRing, outer * 0.5f);
        }
}
}
