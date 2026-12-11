using Hallow.Net;
using Hallow.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Hallow.UI
{
    /// <summary>Main menu: the poster art exactly as drawn, brought to life by the Hallow/MenuArt shader
    /// (Graphics.Blit into a RenderTexture shown full screen). Its four drawn buttons are live:
    /// PLAY = single player with a bot teammate, MULTIPLAYER = host / join by IP, SETTINGS, QUIT.</summary>
    [RequireComponent(typeof(UIDocument))]
    public class MainMenuController : MonoBehaviour
    {
        /// <summary>The drawn buttons on the poster, in its pixels (x0, y0, x1, y1; y down).</summary>
        public static readonly Vector4[] ButtonRects =
        {
            new(183f, 631f, 393f, 686f), // PLAY
            new(418f, 631f, 627f, 686f), // MULTIPLAYER
            new(653f, 631f, 861f, 686f), // SETTINGS
            new(887f, 631f, 1095f, 686f), // QUIT
        };

        /// <summary>Automated screenshots (AutoPilot -hw-menu-hover): show this button as hovered.</summary>
        public static int ForceHover = -1;

        static readonly int HoverId = Shader.PropertyToID("_Hover");
        static readonly int PressId = Shader.PropertyToID("_Press");
        static readonly int DimId = Shader.PropertyToID("_Dim");
        static readonly int ArtSizeId = Shader.PropertyToID("_ArtSize");
        static readonly int[] RectIds =
        {
            Shader.PropertyToID("_Btn0"), Shader.PropertyToID("_Btn1"), Shader.PropertyToID("_Btn2"), Shader.PropertyToID("_Btn3"),
        };

        [SerializeField] StyleSheet styleSheet;
        [Tooltip("The menu poster (copy of Asset/photo_2026-12-10_18-49-09.jpg).")]
        [SerializeField] Texture2D art;
        [Tooltip("Material with the Hallow/MenuArt shader.")]
        [SerializeField] Material artMaterial;
        [Tooltip("Poster area that always stays on screen (x0, y0, x1, y1): the title and the buttons.")]
        [SerializeField] Vector4 safeArea = new(150f, 20f, 1130f, 700f);

        VisualElement root, stage, multiplayer, settings, connecting;
        Label message, connectingLabel;
        Button cancelButton;
        TextField ipField;
        RenderTexture rt;
        Material mat;
        float connectStarted, dim;
        int hovered = -1, pressed = -1;
        readonly float[] hover = new float[4], press = new float[4];
        bool panelOpen;

        Vector2 ArtSize => art != null ? new Vector2(art.width, art.height) : new Vector2(1280f, 720f);

        void OnEnable()
        {
            HallowInput.UiOpen = true;
            HallowInput.LockCursor(false);
            GameSettings.Apply();
            CreateArt();
            Build();
        }

        void OnDisable()
        {
            if (rt != null)
            {
                rt.Release();
                Destroy(rt);
                rt = null;
            }
            if (mat != null) Destroy(mat);
            mat = null;
        }

        // ------------------------------------------------------------------ art

        void CreateArt()
        {
            if (art == null || artMaterial == null || rt != null) return;
            mat = new Material(artMaterial) { name = "MenuArt (runtime)" };
            mat.SetVector(ArtSizeId, ArtSize);
            for (int i = 0; i < ButtonRects.Length; i++) mat.SetVector(RectIds[i], ButtonRects[i]);
            // 1.5x the poster: crisp at 1080p, effects drawn finer than the picture's own pixels
            rt = new RenderTexture(Mathf.RoundToInt(art.width * 1.5f), Mathf.RoundToInt(art.height * 1.5f), 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = "MenuArt",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            rt.Create();
            RenderArt();
        }

        void RenderArt()
        {
            if (rt == null || mat == null) return;
            mat.SetVector(HoverId, new Vector4(hover[0], hover[1], hover[2], hover[3]));
            mat.SetVector(PressId, new Vector4(press[0], press[1], press[2], press[3]));
            mat.SetFloat(DimId, dim);
            Graphics.Blit(art, rt, mat);
        }

        // ------------------------------------------------------------------ layout

        void Build()
        {
            root = Ui.Root(GetComponent<UIDocument>(), styleSheet);
            root.AddToClassList("menu-root");
            root.style.backgroundColor = Color.black;
            root.style.overflow = Overflow.Hidden;

            var picture = rt != null ? Background.FromRenderTexture(rt) : Background.FromTexture2D(art);

            // only seen on very wide screens: the same picture, dark, filling the bars
            var backdrop = Ui.Box(root, "menu-backdrop");
            backdrop.style.position = Position.Absolute;
            backdrop.style.left = backdrop.style.top = backdrop.style.right = backdrop.style.bottom = 0;
            backdrop.style.backgroundImage = picture;
            backdrop.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            backdrop.style.unityBackgroundImageTintColor = new Color(0.25f, 0.25f, 0.28f);
            backdrop.pickingMode = PickingMode.Ignore;

            stage = Ui.Box(root, "menu-stage");
            stage.style.position = Position.Absolute;
            stage.style.backgroundImage = picture;
            stage.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));

            System.Action[] actions = { OnPlay, () => ShowPanel(multiplayer), () => ShowPanel(settings), Quit };
            string[] names = { "PLAY", "MULTIPLAYER", "SETTINGS", "QUIT" };
            Vector2 size = ArtSize;
            for (int i = 0; i < ButtonRects.Length; i++)
            {
                int idx = i;
                Vector4 r = ButtonRects[i];
                var b = new Button(actions[i]) { name = names[i], text = "" };
                b.AddToClassList("art-btn");
                // inline style: the drawn button is the look, the element only catches the mouse
                b.style.position = Position.Absolute;
                b.style.left = Length.Percent(r.x / size.x * 100f);
                b.style.top = Length.Percent(r.y / size.y * 100f);
                b.style.width = Length.Percent((r.z - r.x) / size.x * 100f);
                b.style.height = Length.Percent((r.w - r.y) / size.y * 100f);
                b.style.backgroundColor = Color.clear;
                b.style.borderTopWidth = b.style.borderBottomWidth = b.style.borderLeftWidth = b.style.borderRightWidth = 0;
                b.style.marginLeft = b.style.marginRight = b.style.marginTop = b.style.marginBottom = 0;
                b.RegisterCallback<PointerEnterEvent>(_ => hovered = idx);
                b.RegisterCallback<PointerLeaveEvent>(_ =>
                {
                    if (hovered == idx) hovered = -1;
                    if (pressed == idx) pressed = -1;
                });
                b.RegisterCallback<FocusInEvent>(_ => hovered = idx);
                b.RegisterCallback<FocusOutEvent>(_ =>
                {
                    if (hovered == idx) hovered = -1;
                });
                b.RegisterCallback<PointerDownEvent>(_ => pressed = idx, TrickleDown.TrickleDown);
                b.RegisterCallback<PointerUpEvent>(_ => pressed = -1, TrickleDown.TrickleDown);
                stage.Add(b);
            }

            message = Ui.Text(stage, ConnectionManager.LastMessage ?? "", "menu-message", "warn");
            message.style.position = Position.Absolute;
            message.style.left = message.style.right = 0;
            message.style.top = Length.Percent(80f);
            message.pickingMode = PickingMode.Ignore;
            Ui.Show(message, !string.IsNullOrEmpty(message.text));
            ConnectionManager.LastMessage = null;

            BuildMultiplayer();
            settings = Ui.Box(root, "overlay", "menu-overlay");
            var settingsCol = Ui.Box(settings);
            settingsCol.style.alignItems = Align.Center;
            SettingsPanel.Build(settingsCol, () => ShowPanel(null));
            var help = Ui.Box(settingsCol, "panel");
            help.style.marginTop = 12;
            help.style.width = 620;
            Ui.Text(help,
                "Boshqaruv:  WASD yurish · Shift yugurish · Space sakrash · Sichqoncha chap tugma otish · R o'q joylash\n" +
                "B qurish rejimi · 1/2/3 turret / to'p / barrikada · Q/E burish · O'ng tugma bekor · F tayyor · Esc pauza",
                "small");

            connecting = Ui.Box(root, "overlay", "menu-overlay");
            var cp = Ui.Box(connecting, "panel");
            cp.style.width = 420;
            connectingLabel = Ui.Text(cp, "Ulanmoqda...", "title");
            cancelButton = Ui.Btn(cp, "Bekor qilish", () => ConnectionManager.Instance?.ReturnToMenu());

            ShowPanel(null);
            root.RegisterCallback<GeometryChangedEvent>(_ => Layout());
        }

        void BuildMultiplayer()
        {
            multiplayer = Ui.Box(root, "overlay", "menu-overlay");
            var panel = Ui.Box(multiplayer, "panel");
            panel.style.width = 480;
            Ui.Text(panel, "MULTIPLAYER", "title");
            Ui.Text(panel, "Do'stingiz bilan LAN yoki IP orqali birga o'ynang.\nYolg'iz boshlasangiz, sherigingiz bot bo'ladi.", "small")
                .style.marginBottom = 10;
            Ui.Btn(panel, "O'yin yaratish (Host)", OnHost, true);

            ipField = new TextField("Do'stingiz IP manzili") { value = GameSettings.LastIp };
            ipField.AddToClassList("field");
            ipField.style.marginTop = 14;
            panel.Add(ipField);
            Ui.Btn(panel, "Ulanish", OnJoin);

            var ips = string.Join(", ", ConnectionManager.LocalAddresses());
            Ui.Text(panel, $"Sizning IP manzilingiz: {ips}   (port {ConnectionManager.Port})", "small").style.marginBottom = 10;
            Ui.Btn(panel, "Orqaga", () => ShowPanel(null));
        }

        /// <summary>Fit the poster: cover the screen, but never crop the title or the buttons.</summary>
        void Layout()
        {
            float w = root.layout.width, h = root.layout.height;
            if (w <= 1f || h <= 1f || stage == null) return;
            Vector2 a = ArtSize;
            float cover = Mathf.Max(w / a.x, h / a.y);
            float s = Mathf.Min(cover, Mathf.Min(w / (safeArea.z - safeArea.x), h / (safeArea.w - safeArea.y)));
            stage.style.width = a.x * s;
            stage.style.height = a.y * s;
            stage.style.left = (w - a.x * s) * 0.5f;
            stage.style.top = (h - a.y * s) * 0.5f;
        }

        void ShowPanel(VisualElement panel)
        {
            Ui.Show(multiplayer, panel == multiplayer && panel != null);
            Ui.Show(settings, panel == settings && panel != null);
            Ui.Show(connecting, panel == connecting && panel != null);
            panelOpen = panel != null;
            hovered = pressed = -1;
        }

        // ------------------------------------------------------------------ actions

        void OnPlay()
        {
            var cm = ConnectionManager.Instance;
            if (cm == null) return;
            if (!cm.HostSolo())
            {
                ShowMessage(ConnectionManager.LastMessage ?? "Xatolik.");
                return;
            }
            connectingLabel.text = "Yuklanmoqda...";
            Ui.Show(cancelButton, false);
            ShowPanel(connecting);
        }

        void OnHost()
        {
            var cm = ConnectionManager.Instance;
            if (cm == null) return;
            if (!cm.Host()) ShowMessage(ConnectionManager.LastMessage ?? "Xatolik.");
        }

        void OnJoin()
        {
            var cm = ConnectionManager.Instance;
            if (cm == null) return;
            string ip = ipField.value;
            GameSettings.LastIp = ip;
            PlayerPrefs.Save();
            if (!cm.Join(ip))
            {
                ShowMessage(ConnectionManager.LastMessage ?? "Xatolik.");
                return;
            }
            connectStarted = Time.unscaledTime;
            connectingLabel.text = $"{ip.Trim()} ga ulanmoqda...";
            Ui.Show(cancelButton, true);
            ShowPanel(connecting);
        }

        void ShowMessage(string text)
        {
            message.text = text;
            Ui.Show(message, !string.IsNullOrEmpty(text));
            ShowPanel(null);
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            int hot = ForceHover >= 0 ? ForceHover : hovered;
            for (int i = 0; i < hover.Length; i++)
            {
                hover[i] = Mathf.MoveTowards(hover[i], !panelOpen && hot == i ? 1f : 0f, dt * 6f);
                press[i] = Mathf.MoveTowards(press[i], !panelOpen && pressed == i ? 1f : 0f, dt * 14f);
            }
            dim = Mathf.MoveTowards(dim, panelOpen ? 1f : 0f, dt * 4f);

            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame && panelOpen && !IsShown(connecting)) ShowPanel(null);
            RenderArt();

            // "connecting..." dots (joining a friend; PLAY shows a plain "loading")
            if (!IsShown(connecting) || NetworkManager.Singleton == null || !IsShown(cancelButton)) return;
            int dots = 1 + (int)((Time.unscaledTime - connectStarted) * 2f) % 3;
            connectingLabel.text = connectingLabel.text.TrimEnd('.') + new string('.', dots);
        }

        static bool IsShown(VisualElement e) => e != null && e.style.display != DisplayStyle.None;

        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
