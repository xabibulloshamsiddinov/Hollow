using UnityEngine;
using UnityEngine.InputSystem;

namespace Hallow.Player
{
    /// <summary>All gameplay input, built in code (keyboard + mouse and gamepad).</summary>
    public static class HallowInput
    {
        static InputActionMap map;

        public static InputAction Move, LookMouse, LookStick, Jump, Sprint, Fire, Reload, Build, Rotate, Swap, Aim,
            Slot1, Slot2, Slot3, Cancel, Pause, Ready, StartGame, Interact, Grenade;

        /// <summary>True while a menu needs the mouse; gameplay ignores input then.</summary>
        public static bool UiOpen;

        public static void Ensure()
        {
            if (map != null) return;
            map = new InputActionMap("Gameplay");

            Move = map.AddAction("Move", InputActionType.Value);
            Move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            Move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            Move.AddBinding("<Gamepad>/leftStick");

            LookMouse = map.AddAction("LookMouse", InputActionType.Value, "<Mouse>/delta");
            LookStick = map.AddAction("LookStick", InputActionType.Value, "<Gamepad>/rightStick");

            Jump = Button("Jump", "<Keyboard>/space", "<Gamepad>/buttonSouth");
            Sprint = Button("Sprint", "<Keyboard>/leftShift", "<Gamepad>/leftStickPress");
            Fire = Button("Fire", "<Mouse>/leftButton", "<Gamepad>/rightTrigger");
            Reload = Button("Reload", "<Keyboard>/r", "<Gamepad>/buttonWest");
            Build = Button("Build", "<Keyboard>/b", "<Gamepad>/buttonNorth");
            Cancel = Button("Cancel", "<Mouse>/rightButton", "<Gamepad>/buttonEast");
            Pause = Button("Pause", "<Keyboard>/escape", "<Gamepad>/start");
            Ready = Button("Ready", "<Keyboard>/f", "<Gamepad>/select");
            StartGame = Button("StartGame", "<Keyboard>/enter", "<Gamepad>/rightStickPress");
            StartGame.AddBinding("<Keyboard>/numpadEnter");
            // E is also "rotate" while build mode is open; PlayerInteractor ignores it then
            Interact = Button("Interact", "<Keyboard>/e", "<Gamepad>/dpad/down");
            Grenade = Button("Grenade", "<Keyboard>/g", "<Gamepad>/leftTrigger");
            // Q: next gun (in build mode Q rotates instead, the weapon ignores it then); RMB: aim / sniper scope
            Swap = Button("Swap", "<Keyboard>/q", "<Gamepad>/rightShoulder");
            Aim = Button("Aim", "<Mouse>/rightButton", "<Gamepad>/leftShoulder");
            Slot1 = Button("Slot1", "<Keyboard>/1", "<Gamepad>/dpad/left");
            Slot2 = Button("Slot2", "<Keyboard>/2", "<Gamepad>/dpad/up");
            Slot3 = Button("Slot3", "<Keyboard>/3", "<Gamepad>/dpad/right");

            Rotate = map.AddAction("Rotate", InputActionType.Value);
            Rotate.AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/q").With("Positive", "<Keyboard>/e");
            Rotate.AddCompositeBinding("1DAxis").With("Negative", "<Gamepad>/leftShoulder").With("Positive", "<Gamepad>/rightShoulder");

            map.Enable();
        }

        static InputAction Button(string name, string kb, string pad)
        {
            var a = map.AddAction(name, InputActionType.Button, kb);
            a.AddBinding(pad);
            return a;
        }

        /// <summary>Button pressed this frame, and gameplay currently has the input.</summary>
        public static bool Pressed(InputAction a) => !UiOpen && a != null && a.WasPressedThisFrame();

        public static bool Held(InputAction a) => !UiOpen && a != null && a.IsPressed();

        public static void LockCursor(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }
    }

    /// <summary>Player preferences (PlayerPrefs).</summary>
    public static class GameSettings
    {
        const string SensKey = "hw.sensitivity", VolKey = "hw.volume", InvertKey = "hw.invertY", IpKey = "hw.lastIp";

        public static float Sensitivity
        {
            get => PlayerPrefs.GetFloat(SensKey, 0.12f);
            set => PlayerPrefs.SetFloat(SensKey, Mathf.Clamp(value, 0.02f, 0.6f));
        }

        public static float Volume
        {
            get => PlayerPrefs.GetFloat(VolKey, 0.8f);
            set
            {
                PlayerPrefs.SetFloat(VolKey, Mathf.Clamp01(value));
                AudioListener.volume = Mathf.Clamp01(value);
            }
        }

        public static bool InvertY
        {
            get => PlayerPrefs.GetInt(InvertKey, 0) == 1;
            set => PlayerPrefs.SetInt(InvertKey, value ? 1 : 0);
        }

        public static string LastIp
        {
            get => PlayerPrefs.GetString(IpKey, "127.0.0.1");
            set => PlayerPrefs.SetString(IpKey, value ?? "");
        }

        public static void Apply()
        {
            AudioListener.volume = Volume;
        }
    }
}
