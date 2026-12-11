using System;
using System.Collections.Generic;
using System.Linq;
using Hallow.Player;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hallow.UI
{
    /// <summary>Small helpers to build UI Toolkit screens in code (styles live in Hallow.uss).</summary>
    public static class Ui
    {
        public static VisualElement Box(VisualElement parent, params string[] classes)
        {
            var e = new VisualElement();
            foreach (var c in classes) e.AddToClassList(c);
            parent?.Add(e);
            return e;
        }

        public static Label Text(VisualElement parent, string text, params string[] classes)
        {
            var l = new Label(text);
            foreach (var c in classes) l.AddToClassList(c);
            parent?.Add(l);
            return l;
        }

        public static Button Btn(VisualElement parent, string text, Action onClick, bool primary = false)
        {
            var b = new Button(onClick) { text = text };
            b.AddToClassList("btn");
            if (primary) b.AddToClassList("btn--primary");
            parent?.Add(b);
            return b;
        }

        public static VisualElement Bar(VisualElement parent, string fillClass, out VisualElement fill)
        {
            var bar = Box(parent, "bar");
            fill = Box(bar, "bar-fill", fillClass);
            return bar;
        }

        public static void SetFill(VisualElement fill, float fraction)
        {
            fill.style.width = Length.Percent(Mathf.Clamp01(fraction) * 100f);
        }

        public static void Show(VisualElement e, bool on)
        {
            if (e != null) e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        public static VisualElement Root(UIDocument doc, StyleSheet sheet)
        {
            var root = doc.rootVisualElement;
            root.Clear();
            if (sheet != null && !root.styleSheets.Contains(sheet)) root.styleSheets.Add(sheet);
            var r = Box(root, "root");
            r.pickingMode = PickingMode.Ignore;
            return r;
        }

        public static string Clock(float seconds)
        {
            int s = Mathf.CeilToInt(Mathf.Max(0f, seconds));
            return $"{s / 60}:{s % 60:00}";
        }
    }

    /// <summary>Settings form shared by the main menu and the pause menu.</summary>
    public static class SettingsPanel
    {
        public static VisualElement Build(VisualElement parent, Action onBack)
        {
            var panel = Ui.Box(parent, "panel");
            panel.style.width = 560;
            Ui.Text(panel, "Sozlamalar", "title");

            var sens = new Slider("Sichqoncha sezgirligi", 0.02f, 0.6f) { value = GameSettings.Sensitivity, showInputField = true };
            sens.AddToClassList("field");
            sens.RegisterValueChangedCallback(e => GameSettings.Sensitivity = e.newValue);
            panel.Add(sens);

            var vol = new Slider("Ovoz balandligi", 0f, 1f) { value = GameSettings.Volume, showInputField = true };
            vol.AddToClassList("field");
            vol.RegisterValueChangedCallback(e => GameSettings.Volume = e.newValue);
            panel.Add(vol);

            var invert = new Toggle("Y o'qini teskari qilish") { value = GameSettings.InvertY };
            invert.AddToClassList("field");
            invert.RegisterValueChangedCallback(e => GameSettings.InvertY = e.newValue);
            panel.Add(invert);

            var full = new Toggle("To'liq ekran") { value = Screen.fullScreenMode != FullScreenMode.Windowed };
            full.AddToClassList("field");
            full.RegisterValueChangedCallback(e =>
                Screen.fullScreenMode = e.newValue ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);
            panel.Add(full);

            var res = Screen.resolutions
                .Select(r => new Vector2Int(r.width, r.height))
                .Distinct()
                .OrderByDescending(r => r.x * r.y)
                .ToList();
            if (res.Count > 0)
            {
                var names = res.Select(r => $"{r.x} x {r.y}").ToList();
                string cur = $"{Screen.width} x {Screen.height}";
                var resField = new DropdownField("Ekran o'lchami", names, Mathf.Max(0, names.IndexOf(cur)));
                resField.AddToClassList("field");
                resField.RegisterValueChangedCallback(e =>
                {
                    int i = names.IndexOf(e.newValue);
                    if (i >= 0) Screen.SetResolution(res[i].x, res[i].y, Screen.fullScreenMode);
                });
                panel.Add(resField);
            }

            var q = new List<string>(QualitySettings.names);
            if (q.Count > 1)
            {
                var quality = new DropdownField("Grafika sifati", q, QualitySettings.GetQualityLevel());
                quality.AddToClassList("field");
                quality.RegisterValueChangedCallback(e =>
                {
                    int i = q.IndexOf(e.newValue);
                    if (i >= 0) QualitySettings.SetQualityLevel(i, true);
                });
                panel.Add(quality);
            }

            Ui.Btn(panel, "Orqaga", () =>
            {
                PlayerPrefs.Save();
                onBack?.Invoke();
            });
            return panel;
        }
    }
}
