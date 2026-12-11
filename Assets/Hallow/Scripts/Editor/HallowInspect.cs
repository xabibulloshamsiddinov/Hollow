using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Hallow.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Hallow.EditorTools
{
    /// <summary>Batch-mode checks on the built campus scene (no play mode, no player build):
    /// <list type="bullet">
    /// <item><see cref="WalkTest"/>: a character controller with the player's size walks fixed routes (through the
    /// doors, up the inside and outside stairs to the roof, round the galleries) and reports where it gets stuck
    /// and what it is stuck on.</item>
    /// <item><see cref="RenderViews"/>: renders camera views of the building to PNGs (-hwOut DIR).</item>
    /// </list></summary>
    public static class HallowInspect
    {
        const string Scene = "Assets/Hallow/Scenes/Campus.unity";
        static readonly StringBuilder Report = new();

        static void Log(string s)
        {
            Report.AppendLine(s);
            Debug.Log("[Inspect] " + s);
        }

        static string Arg(string name, string fallback)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
                if (a[i] == name)
                    return a[i + 1];
            return fallback;
        }

        // ------------------------------------------------------------------ walk test

        const float Rt = 16.15f; // roof top

        static List<(string name, Vector3 start, Vector2[] path)> Routes()
        {
            var r = new List<(string, Vector3, Vector2[])>
            {
                ("asosiy eshikdan kirish-chiqish", new Vector3(-2f, 0.3f, -20f),
                    new[] { new Vector2(-2f, -10f), new Vector2(-2f, -20f) }),
                ("NAZORAT (o'tolmasligi kerak): deraza orqali", new Vector3(-17f, 0.3f, -20f), new[] { new Vector2(-17f, -10f) }),
                ("orqa eshikdan chiqish", new Vector3(-19f, 0.3f, 11f), new[] { new Vector2(-19f, 18f) }),
                ("yon orqa eshik (sharq)", new Vector3(11f, 0.3f, 18f), new[] { new Vector2(11f, 10f) }),
            };
            // inside stairs: from the stair hall up every flight to the roof
            var inside = new List<Vector2> { new(20.95f, 7.6f) };
            for (int f = 0; f < 4; f++)
            {
                inside.Add(new Vector2(20.95f, 12.9f));
                inside.Add(new Vector2(22.95f, 13.0f));
                inside.Add(new Vector2(22.95f, 7.9f));
                if (f < 3) inside.Add(new Vector2(20.95f, 7.9f));
            }
            inside.Add(new Vector2(15f, 5f));
            r.Add(("ichki zina: 1-qavatdan tomga", new Vector3(16f, 0.3f, 7f), inside.ToArray()));
            // outside stair (east facade)
            var outside = new List<Vector2> { new(25.7f, 5.4f) };
            for (int f = 0; f < 4; f++)
            {
                outside.Add(new Vector2(25.7f, 13.0f));
                outside.Add(new Vector2(27.3f, 13.0f));
                outside.Add(new Vector2(27.3f, 5.4f));
                if (f < 3) outside.Add(new Vector2(25.7f, 5.4f));
            }
            outside.Add(new Vector2(23f, 5.4f));
            outside.Add(new Vector2(17f, 5.4f));
            r.Add(("tashqi zina: yerdan tomga", new Vector3(26f, 0.3f, 1f), outside.ToArray()));
            // galleries (start in the stair hall of that floor)
            r.Add(("2-qavat galereyasi", new Vector3(16f, 4.3f, 3.5f), new[]
            {
                new Vector2(11.2f, 3.2f), new Vector2(11.2f, -12.7f), new Vector2(-11.2f, -12.7f), new Vector2(-11.2f, 3f),
                new Vector2(-11.2f, 5.4f), new Vector2(11.2f, 5.4f),
            }));
            r.Add(("4-qavat galereyasi", new Vector3(16f, 12.3f, 3.5f), new[]
            {
                new Vector2(11.2f, 3.2f), new Vector2(11.2f, -12.7f), new Vector2(-11.2f, -12.7f), new Vector2(-11.2f, 3f),
                new Vector2(-11.2f, 5.4f), new Vector2(11.2f, 5.4f),
            }));
            r.Add(("tom bo'ylab", new Vector3(15f, Rt + 0.2f, 5f), new[]
            {
                new Vector2(20f, -11f), new Vector2(-20f, -11f), new Vector2(-20f, 11f), new Vector2(16f, 11f), new Vector2(15f, 5f),
            }));
            return r;
        }

        public static void WalkTest()
        {
            EditorSceneManager.OpenScene(Scene);
            Physics.SyncTransforms();
            var go = new GameObject("WalkProbe") { layer = Layers.Player };
            var cc = go.AddComponent<CharacterController>();
            cc.height = 1.8f;
            cc.radius = 0.35f;
            cc.stepOffset = 0.45f;
            cc.slopeLimit = 50f;
            cc.center = new Vector3(0f, 0.9f, 0f);
            int failed = 0;
            foreach (var (name, start, path) in Routes())
            {
                cc.enabled = false;
                go.transform.position = start;
                cc.enabled = true;
                Physics.SyncTransforms();
                string result = Walk(cc, path, out bool ok);
                if (!ok) failed++;
                Log($"{(ok ? "OK  " : "FAIL")} {name}: {result}");
            }
            UnityEngine.Object.DestroyImmediate(go);
            Log($"walk test: {failed} route(s) failed");
            File.WriteAllText(Arg("-hwOut", "walk_report.txt"), Report.ToString());
        }

        static string Walk(CharacterController cc, Vector2[] path, out bool ok)
        {
            const float dt = 1f / 60f, speed = 4.5f, gravity = -20f;
            float vy = 0f;
            var t = cc.transform;
            for (int i = 0; i < path.Length; i++)
            {
                Vector2 target = path[i];
                float best = float.MaxValue, sinceBest = 0f, time = 0f;
                while (true)
                {
                    Vector3 p = t.position;
                    Vector2 d = target - new Vector2(p.x, p.z);
                    float dist = d.magnitude;
                    if (dist < 0.35f) break;
                    if (dist < best - 0.05f)
                    {
                        best = dist;
                        sinceBest = 0f;
                    }
                    sinceBest += dt;
                    time += dt;
                    if (sinceBest > 1.5f || time > 40f)
                    {
                        ok = false;
                        return $"tiqilib qoldi {i}-nuqtada {Fmt(p)} (nishon {target.x:0.0},{target.y:0.0}); atrofida: {Around(p)}";
                    }
                    Vector2 step = d / dist * speed;
                    vy = cc.isGrounded ? -2f : vy + gravity * dt;
                    cc.Move(new Vector3(step.x, vy, step.y) * dt);
                    if (t.position.y < -5f)
                    {
                        ok = false;
                        return $"yerdan pastga tushib ketdi {i}-nuqtada";
                    }
                }
            }
            ok = true;
            return $"yetib keldi {Fmt(t.position)}";
        }

        static string Fmt(Vector3 v) => $"({v.x:0.00}, {v.y:0.00}, {v.z:0.00})";

        static readonly Collider[] Near = new Collider[16];

        static string Around(Vector3 p)
        {
            int n = Physics.OverlapCapsuleNonAlloc(p + Vector3.up * 0.3f, p + Vector3.up * 1.55f, 0.55f, Near, ~(1 << Layers.Player),
                QueryTriggerInteraction.Ignore);
            var names = new List<string>();
            for (int i = 0; i < n; i++)
            {
                var c = Near[i];
                var parent = c.transform.parent != null ? c.transform.parent.name + "/" : "";
                names.Add($"{parent}{c.name}[{LayerMask.LayerToName(c.gameObject.layer)}] {Fmt(c.bounds.min)}..{Fmt(c.bounds.max)}");
            }
            return names.Count == 0 ? "hech narsa" : string.Join("; ", names);
        }

        // ------------------------------------------------------------------ renders

        static readonly (string name, Vector3 pos, Vector3 look)[] Views =
        {
            ("front", new Vector3(0f, 9f, -46f), new Vector3(0f, 8f, 0f)),
            ("front_left", new Vector3(-40f, 10f, -34f), new Vector3(-10f, 8f, 0f)),
            ("front_right", new Vector3(42f, 10f, -32f), new Vector3(10f, 8f, 0f)),
            ("back_left", new Vector3(-42f, 12f, 34f), new Vector3(-8f, 8f, 0f)),
            ("back_right", new Vector3(44f, 12f, 30f), new Vector3(10f, 8f, 4f)),
            ("corner_sw", new Vector3(-30f, 3f, -20f), new Vector3(-24f, 8f, -14f)),
            ("corner_se", new Vector3(30f, 3f, -20f), new Vector3(24f, 8f, -14f)),
            ("east_stair", new Vector3(38f, 6f, 0f), new Vector3(26f, 8f, 9f)),
            ("roof", new Vector3(-22f, 24f, -22f), new Vector3(4f, 15f, 4f)),
            ("lobby", new Vector3(-8f, 1.7f, -12f), new Vector3(4f, 3f, 2f)),
            ("gallery2", new Vector3(11.2f, 5.9f, -11f), new Vector3(11f, 5f, 4f)),
            ("stair_in", new Vector3(16f, 1.7f, 6f), new Vector3(21f, 2.5f, 11f)),
            ("stair_up", new Vector3(22.9f, 6.3f, 7.5f), new Vector3(22.9f, 7.5f, 12f)),
            ("classroom", new Vector3(-22f, 5.8f, -12f), new Vector3(-14f, 4.5f, -2f)),
        };

        public static void RenderViews()
        {
            EditorSceneManager.OpenScene(Scene);
            string dir = Arg("-hwOut", "renders");
            Directory.CreateDirectory(dir);
            // the building's lights come on at runtime; show them as in game
            foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (l.name == "RoomLight" || l.name == "RoofLight")
                    l.enabled = true;
            var camGo = new GameObject("InspectCam");
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 60f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 600f;
            var data = camGo.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            foreach (var (name, pos, look) in Views)
            {
                camGo.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos));
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
                Log($"rendered {name}");
            }
            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(camGo);
            rt.Release();
        }
    }
}
