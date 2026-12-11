using System.Collections.Generic;
using System.Linq;
using Hallow.Building;
using Hallow.Combat;
using Hallow.Core;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;

namespace Hallow.EditorTools
{
    /// <summary>The Millat Umidi University building after the user's reference elevations
    /// (Asset/building): 4 floors of white ribbed cladding with dark floor bands, orange box frames around
    /// the balconies and some windows, a glass ground floor at the front with the orange-framed entrance,
    /// a glazed centre section with fins and a roof canopy carrying the name, solid back with doors.
    /// Inside: a full-height atrium with the festive tree, galleries on every floor, classrooms, a switchback
    /// stair in the north-east corner and an outside steel stair on the east facade (both open up to the
    /// roof, where turrets can be built), furniture on every floor, the armory and the med bay on the 2nd floor and
    /// the generator room (the heart the zombies want) behind the lobby. All 11 ground floor doors and
    /// windows are <see cref="Breach"/>es the zombies have to smash first.</summary>
    public static partial class CampusBlockoutBuilder
    {
        // ------------------------------------------------------------------ layout (metres, front = -Z)

        const float HX = 24f, HZ = 14f, WT = 0.3f;                // outer wall centre lines and thickness
        const float IX = HX - WT * 0.5f, IZ = HZ - WT * 0.5f;     // inner faces of the outer walls
        const float G = 0.15f, SlabT = 0.3f, IT = 0.2f;           // ground floor top, slab, inner wall
        const float AX = 10f, AZ0 = -11.5f, AZ1 = 4f;             // atrium void
        const float WX = 12.4f, NZ = 6.4f, HeartX = 7f;           // wing walls, north rooms, heart room
        const float SX0 = 20.05f, SZ0 = 8.65f, SDiv0 = 21.85f, SDiv1 = 22.05f, SLand = 12.25f; // stair core
        const float Parapet = 1.1f, PentH = 3.45f;
        static readonly Vector3 TreePos = new(0f, G, -3.75f);

        static float Fy(int f) => G + FloorH * f;   // floor top of floor f (0 = ground, 4 = roof)

        struct BreachSpec
        {
            public string name;
            public char side;
            public float c, w, h;

            public BreachSpec(string name, char side, float c, float w, float h)
            {
                this.name = name;
                this.side = side;
                this.c = c;
                this.w = w;
                this.h = h;
            }
        }

        static readonly BreachSpec[] BreachSpecs =
        {
            new("Asosiy eshik", 'S', -2f, 3f, 2.9f),
            new("Deraza", 'S', -17f, 2.4f, 2.8f),
            new("Deraza", 'S', 15f, 2.4f, 2.8f),
            new("Orqa eshik", 'N', -19f, 2.4f, 2.8f),
            new("Orqa eshik", 'N', -14.5f, 1.6f, 2.6f),
            new("Orqa eshik", 'N', 11f, 1.6f, 2.6f),
            new("Orqa eshik", 'N', 16.5f, 2.4f, 2.8f),
            new("Yon deraza", 'W', -6f, 2.4f, 2.8f),
            new("Yon deraza", 'W', 6f, 2.4f, 2.8f),
            new("Yon deraza", 'E', -6f, 2.4f, 2.8f),
            new("Yon deraza", 'E', 3f, 2.4f, 2.8f),
        };

        static readonly (char side, int floor, float c)[] BalconySpecs =
        {
            ('S', 1, -10f), ('S', 2, -19f), ('S', 3, -10f), ('S', 2, 16f), ('S', 3, 16f),
            ('N', 1, 16f), ('N', 2, -16f), ('N', 3, 6f), ('W', 2, -8f), ('E', 3, -6f),
        };

        static readonly Vector3[] RoofMounts = { new(-20f, 0f, -11f), new(20f, 0f, -11f), new(-20f, 0f, 11f), new(16f, 0f, 11f) };

        struct Side
        {
            public char id;
            public bool alongX;
            public float c, sign, a, b;
        }

        static Side Sd(char id) => id switch
        {
            'S' => new Side { id = 'S', alongX = true, c = -HZ, sign = -1f, a = -HX - WT * 0.5f, b = HX + WT * 0.5f },
            'N' => new Side { id = 'N', alongX = true, c = HZ, sign = 1f, a = -HX - WT * 0.5f, b = HX + WT * 0.5f },
            'W' => new Side { id = 'W', alongX = false, c = -HX, sign = -1f, a = -IZ, b = IZ },
            _ => new Side { id = 'E', alongX = false, c = HX, sign = 1f, a = -IZ, b = IZ },
        };

        /// <summary>Point on a facade: along-wall coordinate u, height y, d metres out from the wall's centre plane.</summary>
        static Vector3 SP(Side s, float u, float y, float d = 0f) =>
            s.alongX ? new Vector3(u, y, s.c + s.sign * d) : new Vector3(s.c + s.sign * d, y, u);

        static Vector3 SN(Side s) => s.alongX ? new Vector3(0f, 0f, s.sign) : new Vector3(s.sign, 0f, 0f);

        enum HoleKind { Glass, Open }

        struct Hole
        {
            public float a, b, y0, y1;
            public HoleKind kind;
        }

        static Hole GlassHole(float a, float b, float y0, float y1) => new() { a = a, b = b, y0 = y0, y1 = y1, kind = HoleKind.Glass };
        static Hole OpenHole(float a, float b, float y0, float y1) => new() { a = a, b = b, y0 = y0, y1 = y1, kind = HoleKind.Open };

        static Material clad, band, orange, glassClear, mullion, tile, ceilingMat, shutter, steelPlate, board, genBody, genGlow,
            panelOn, panelOff, emergencyMat, gateMat, bedMat, redCross, screenMat, padMat, carpet;

        static readonly List<Light> PowerLights = new(), EmergencyLights = new();
        static readonly List<Renderer> PowerGlow = new();

        static void UniMats()
        {
            clad = EditorMaterials.LitTex("FacadeCladding", ProceduralTextures.Cladding, ProceduralTextures.CladdingN, 3f,
                new Color(1.1f, 1.1f, 1.12f), 0.38f, 0.15f);
            band = EditorMaterials.LitTex("FacadeBand", ProceduralTextures.Concrete, ProceduralTextures.ConcreteN, 2.5f,
                new Color(0.36f, 0.37f, 0.39f), 0.3f, 0.1f);
            orange = EditorMaterials.Lit("FacadeOrange", new Color(0.95f, 0.36f, 0.05f), 0.45f, 0.15f);
            glassClear = EditorMaterials.LitTransparent("GlassClear", new Color(0.55f, 0.68f, 0.74f, 0.2f), 0.95f);
            mullion = EditorMaterials.Lit("Mullion", new Color(0.09f, 0.1f, 0.11f), 0.5f, 0.6f);
            tile = EditorMaterials.LitTex("FloorTile", ProceduralTextures.Paving, ProceduralTextures.PavingN, 1.2f,
                new Color(1.1f, 1.08f, 1.05f), 0.5f);
            ceilingMat = EditorMaterials.LitTex("Ceiling", ProceduralTextures.Plaster, ProceduralTextures.PlasterN, 2f,
                new Color(0.95f, 0.95f, 0.95f), 0.05f);
            shutter = EditorMaterials.LitTex("ShutterMetal", ProceduralTextures.Cladding, ProceduralTextures.CladdingN, 0.9f,
                new Color(0.62f, 0.64f, 0.68f), 0.4f, 0.7f);
            steelPlate = EditorMaterials.LitTex("SteelPlate", ProceduralTextures.Metal, ProceduralTextures.MetalN, 1.2f,
                new Color(2.2f, 2.2f, 2.3f), 0.55f, 0.85f);
            board = EditorMaterials.Lit("Chalkboard", new Color(0.04f, 0.12f, 0.08f), 0.2f);
            genBody = EditorMaterials.Lit("GeneratorBody", new Color(0.55f, 0.42f, 0.08f), 0.45f, 0.5f);
            genGlow = EditorMaterials.Lit("GeneratorGlow", new Color(0.2f, 0.8f, 1f), 0.6f, 0f, new Color(0.6f, 2.4f, 3.2f));
            panelOn = EditorMaterials.Lit("CeilingLampOn", new Color(1f, 0.95f, 0.85f), 0.5f, 0f, new Color(2.6f, 2.3f, 1.8f));
            panelOff = EditorMaterials.Lit("CeilingLampOff", new Color(0.45f, 0.45f, 0.45f), 0.6f);
            emergencyMat = EditorMaterials.Lit("EmergencyLamp", new Color(0.8f, 0.1f, 0.05f), 0.5f, 0f, new Color(3f, 0.25f, 0.1f));
            gateMat = EditorMaterials.LitTex("GateMetal", ProceduralTextures.Metal, ProceduralTextures.MetalN, 0.8f,
                new Color(1.4f, 1.4f, 1.45f), 0.4f, 0.8f);
            bedMat = EditorMaterials.Lit("BedSheet", new Color(0.82f, 0.85f, 0.88f), 0.2f);
            redCross = EditorMaterials.Lit("RedCross", new Color(0.8f, 0.05f, 0.05f), 0.3f, 0f, new Color(1.6f, 0.08f, 0.05f));
            screenMat = EditorMaterials.Lit("ConsoleScreen", new Color(0.1f, 0.5f, 0.3f), 0.8f, 0f, new Color(0.25f, 1.6f, 0.7f));
            padMat = EditorMaterials.Lit("MountPad", new Color(0.9f, 0.65f, 0.1f), 0.3f, 0f, new Color(0.6f, 0.36f, 0.03f));
            carpet = EditorMaterials.LitTex("Carpet", ProceduralTextures.Concrete, ProceduralTextures.ConcreteN, 1.5f,
                new Color(0.32f, 0.12f, 0.12f), 0.05f);
        }

        // ------------------------------------------------------------------ helpers

        static GameObject B(Transform p, string n, float x0, float x1, float y0, float y1, float z0, float z1, Material m,
            bool col = true, int layer = Layers.Environment)
        {
            var size = new Vector3(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0), Mathf.Abs(z1 - z0));
            if (size.x < 0.005f || size.y < 0.005f || size.z < 0.005f) return null;
            return Prim(PrimitiveType.Cube, p, n, new Vector3((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f), size, m, col, layer,
                Vector3.zero);
        }

        /// <summary>Box on a line along X (alongX) or Z: u along it, v = height, c ± thick/2 across.</summary>
        static GameObject WB(Transform p, string n, bool alongX, float c, float thick, float u0, float u1, float v0, float v1, Material m,
            bool col = true, int layer = Layers.Environment) =>
            alongX
                ? B(p, n, u0, u1, v0, v1, c - thick * 0.5f, c + thick * 0.5f, m, col, layer)
                : B(p, n, c - thick * 0.5f, c + thick * 0.5f, v0, v1, u0, u1, m, col, layer);

        /// <summary>Box on a facade: along u, height v, d0..d1 out from the wall centre plane.</summary>
        static GameObject SB(Transform p, string n, Side s, float u0, float u1, float v0, float v1, float d0, float d1, Material m,
            bool col = false, int layer = Layers.Environment)
        {
            float c0 = s.c + s.sign * d0, c1 = s.c + s.sign * d1;
            return s.alongX ? B(p, n, u0, u1, v0, v1, c0, c1, m, col, layer) : B(p, n, c0, c1, v0, v1, u0, u1, m, col, layer);
        }

        /// <summary>A wall with holes: solid pieces around the openings, glass panes in the glazed ones.</summary>
        static void Wall(Transform p, string n, bool alongX, float c, float thick, float a, float b, float y0, float y1, Material m,
            List<Hole> holes)
        {
            void Piece(float u0, float u1, float v0, float v1)
            {
                if (u1 - u0 < 0.01f || v1 - v0 < 0.01f) return;
                WB(p, n, alongX, c, thick, u0, u1, v0, v1, m);
            }

            float cur = a;
            if (holes != null)
            {
                holes.Sort((h1, h2) => h1.a.CompareTo(h2.a));
                foreach (var h in holes)
                {
                    float ha = Mathf.Max(h.a, cur), hb = Mathf.Min(h.b, b);
                    if (hb <= ha) continue;
                    float hy0 = Mathf.Max(y0, h.y0), hy1 = Mathf.Min(y1, h.y1);
                    Piece(cur, ha, y0, y1);
                    Piece(ha, hb, y0, hy0);
                    Piece(ha, hb, hy1, y1);
                    if (h.kind == HoleKind.Glass) Pane(p, alongX, c, ha, hb, hy0, hy1);
                    cur = hb;
                }
            }
            Piece(cur, b, y0, y1);
        }

        /// <summary>Glass that stops players but not bullets (Glass layer), with mullions and a frame.</summary>
        static void Pane(Transform p, bool alongX, float c, float a, float b, float y0, float y1)
        {
            WB(p, "Glass", alongX, c, 0.04f, a, b, y0, y1, glassClear, true, Layers.Glass);
            int n = Mathf.Max(1, Mathf.RoundToInt((b - a) / 1.5f));
            for (int i = 0; i <= n; i++)
            {
                float u = Mathf.Lerp(a, b, i / (float)n);
                WB(p, "Mullion", alongX, c, 0.12f, u - 0.04f, u + 0.04f, y0, y1, mullion, false);
            }
            WB(p, "Frame", alongX, c, 0.12f, a, b, y0, y0 + 0.06f, mullion, false);
            WB(p, "Frame", alongX, c, 0.12f, a, b, y1 - 0.06f, y1, mullion, false);
        }

        static void Rail(Transform p, bool alongX, float c, float a, float b, float y)
        {
            if (b < a) (a, b) = (b, a);
            WB(p, "RailGlass", alongX, c, 0.05f, a, b, y, y + 1.1f, glassClear, true, Layers.Glass);
            WB(p, "Handrail", alongX, c, 0.09f, a, b, y + 1.05f, y + 1.13f, pole, false);
            WB(p, "RailBase", alongX, c, 0.12f, a, b, y, y + 0.08f, band, false);
            int n = Mathf.Max(1, Mathf.RoundToInt((b - a) / 1.6f));
            for (int i = 0; i <= n; i++)
            {
                float u = Mathf.Lerp(a + 0.03f, b - 0.03f, i / (float)n);
                WB(p, "RailPost", alongX, c, 0.07f, u - 0.03f, u + 0.03f, y, y + 1.1f, pole, false);
            }
        }

        static GameObject NetRoot(string name, Vector3 pos, Quaternion rot)
        {
            var go = new GameObject(name);
            go.transform.SetPositionAndRotation(pos, rot);
            go.AddComponent<NetworkObject>();
            return go;
        }

        static void NoStatic(GameObject go)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
        }

        static Transform Point(Transform parent, Vector3 local)
        {
            var go = new GameObject("UsePoint");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            return go.transform;
        }

        static GameObject ColliderOnly(Transform p, string n, Vector3 pos, Quaternion rot, Vector3 size, int layer = Layers.Environment)
        {
            var go = new GameObject(n);
            go.transform.SetParent(p, false);
            go.transform.SetLocalPositionAndRotation(pos, rot);
            go.layer = layer;
            go.AddComponent<BoxCollider>().size = size;
            Static(go);
            return go;
        }

        /// <summary>Ceiling lamp switched by the generator power, plus an optional red emergency light.</summary>
        static void RoomLight(Transform p, float x, float z, float ceilY, bool emergency, float range = 9f)
        {
            var panel = B(p, "LampPanel", x - 0.7f, x + 0.7f, ceilY - 0.06f, ceilY - 0.01f, z - 0.3f, z + 0.3f, panelOff, false);
            panel.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            GameObjectUtility.SetStaticEditorFlags(panel, 0);
            PowerGlow.Add(panel.GetComponent<MeshRenderer>());
            var l = PointLight(p, "RoomLight", new Vector3(x, ceilY - 0.5f, z), new Color(1f, 0.9f, 0.76f), 4.2f, range * 1.15f);
            PowerLights.Add(l);
            if (!emergency) return;
            B(p, "EmergencyLamp", x + 1f, x + 1.3f, ceilY - 0.12f, ceilY - 0.01f, z - 0.1f, z + 0.1f, emergencyMat, false);
            var e = PointLight(p, "EmergencyLight", new Vector3(x + 1.15f, ceilY - 0.4f, z), new Color(1f, 0.16f, 0.08f), 1.3f, range * 0.9f);
            EmergencyLights.Add(e);
        }

        static void SignText(Transform parent, Vector3 pos, Quaternion rot, string text, float charSize, Color color)
        {
            var go = new GameObject("SignText");
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(pos, rot);
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.characterSize = charSize;
            tm.fontSize = 96;
            tm.fontStyle = FontStyle.Bold;
            tm.color = color;
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font == null) return;
            tm.font = font;
            var textMat = AssetDatabase.LoadAssetAtPath<Material>($"{EditorMaterials.Folder}/SignText.mat");
            var shader = Shader.Find("Hallow/WorldText");
            if (textMat == null)
            {
                textMat = new Material(shader);
                AssetDatabase.CreateAsset(textMat, $"{EditorMaterials.Folder}/SignText.mat");
            }
            textMat.shader = shader;
            textMat.mainTexture = font.material.mainTexture;
            textMat.SetColor("_Color", new Color(1.5f, 1.45f, 1.3f));
            EditorUtility.SetDirty(textMat);
            go.GetComponent<MeshRenderer>().sharedMaterial = textMat;
        }

        // ------------------------------------------------------------------ the building

        static void BuildUniversity(Result r, GameConfig config, GameObject giftPrefab)
        {
            UniMats();
            PowerLights.Clear();
            EmergencyLights.Clear();
            PowerGlow.Clear();
            var u = Group(r.environment.transform, "University");
            BuildSlabs(Group(u, "Floors"));
            BuildFacades(Group(u, "Facade"));
            BuildInteriorWalls(Group(u, "InteriorWalls"));
            BuildStairs(Group(u, "Stairs"), r);
            BuildGalleries(Group(u, "Galleries"));
            BuildRoofTop(Group(u, "RoofTop"));
            BuildOutsideStair(Group(u, "OutsideStair"));
            var mg = config.buildables.FirstOrDefault(b => b.kind == BuildKind.MgTurret);
            BuildBalconies(Group(u, "Balconies"), r, mg);
            BuildRooms(Group(u, "Rooms"), r);
            BuildFurniture(Group(u, "Furniture"));
            BuildBreaches(r);
            BuildHeart(r, config);
            BuildFestiveTree(r, giftPrefab);
        }

        // ------------------------------------------------------------------ floors

        static void BuildSlabs(Transform p)
        {
            B(p, "GroundFloor", -IX, IX, 0f, G, -IZ, IZ, tile);
            for (int level = 1; level <= Floors; level++)
            {
                float top = Fy(level), bot = top - SlabT;
                var m = level == Floors ? roof : tile;
                void Slab(float x0, float x1, float z0, float z1)
                {
                    B(p, $"Slab{level}", x0, x1, bot, top, z0, z1, m);
                    B(p, $"Ceiling{level}", x0, x1, bot - 0.02f, bot, z0, z1, ceilingMat, false);
                }
                Slab(-IX, IX, -IZ, AZ0);
                Slab(-IX, -AX, AZ0, AZ1);
                Slab(AX, IX, AZ0, AZ1);
                Slab(-IX, IX, AZ1, SZ0);
                Slab(-IX, SX0, SZ0, IZ);
                // dark fascia along the atrium edges
                if (level < Floors)
                {
                    B(p, "AtriumEdge", -AX, AX, bot - 0.05f, top + 0.02f, AZ0 - 0.05f, AZ0, band, false);
                    B(p, "AtriumEdge", -AX, AX, bot - 0.05f, top + 0.02f, AZ1, AZ1 + 0.05f, band, false);
                    B(p, "AtriumEdge", -AX - 0.05f, -AX, bot - 0.05f, top + 0.02f, AZ0, AZ1, band, false);
                    B(p, "AtriumEdge", AX, AX + 0.05f, bot - 0.05f, top + 0.02f, AZ0, AZ1, band, false);
                }
            }
            // skylight over the atrium (walkable glass on the roof)
            float rt = Fy(Floors);
            B(p, "Skylight", -AX, AX, rt - 0.1f, rt - 0.03f, AZ0, AZ1, glassClear, true, Layers.Glass);
            for (float x = -AX; x <= AX + 0.01f; x += 2.5f)
                B(p, "SkylightBeam", x - 0.08f, x + 0.08f, rt - 0.32f, rt, AZ0, AZ1, band, false);
            B(p, "SkylightBeam", -AX, AX, rt - 0.32f, rt, -3.9f, -3.6f, band, false);
        }

        // ------------------------------------------------------------------ facades

        static bool Clear(float u, float half, IEnumerable<(float c, float half)> blockers)
        {
            foreach (var (c, h) in blockers)
                if (Mathf.Abs(u - c) < half + h)
                    return false;
            return true;
        }

        static IEnumerable<(char side, int floor, float c)> BalconiesOn(char side, int floor) =>
            BalconySpecs.Where(b => b.side == side && b.floor == floor);

        static void BuildFacades(Transform p)
        {
            foreach (char id in "SNWE")
            {
                var s = Sd(id);
                for (int f = 0; f < Floors; f++)
                {
                    float y0 = f == 0 ? 0f : Fy(f), y1 = Fy(f + 1);
                    var holes = new List<Hole>();
                    var boxes = new List<Hole>();
                    if (f == 0) GroundHoles(s, holes);
                    else UpperHoles(s, f, holes, boxes);
                    Wall(p, $"Wall_{id}{f}", s.alongX, s.c, WT, s.a, s.b, y0, y1, f == 0 ? band : clad, holes);
                    // orange box frames around some windows
                    foreach (var h in boxes)
                    {
                        const float m = 0.2f, t = 0.2f;
                        SB(p, "OrangeBox", s, h.a - m - t, h.b + m + t, h.y1 + m, h.y1 + m + t, 0.15f, 0.75f, orange);
                        SB(p, "OrangeBox", s, h.a - m - t, h.b + m + t, h.y0 - m - t, h.y0 - m, 0.15f, 0.75f, orange);
                        SB(p, "OrangeBox", s, h.a - m - t, h.a - m, h.y0 - m, h.y1 + m, 0.15f, 0.75f, orange);
                        SB(p, "OrangeBox", s, h.b + m, h.b + m + t, h.y0 - m, h.y1 + m, 0.15f, 0.75f, orange);
                    }
                }
                // parapet with a dark cap (on the east side open where the outside stair reaches the roof)
                float pr = Fy(Floors);
                var gap = id == 'E' ? new List<Hole> { OpenHole(OSZ0 - 1.6f, OSZ0, pr, pr + Parapet) } : null;
                Wall(p, $"Parapet_{id}", s.alongX, s.c, WT, s.a, s.b, pr, pr + Parapet, clad, gap);
                float ca = s.alongX ? s.a - 0.1f : s.a, cb = s.alongX ? s.b + 0.1f : s.b;
                if (id == 'E')
                {
                    SB(p, "ParapetCap", s, ca, OSZ0 - 1.6f, pr + Parapet, pr + Parapet + 0.15f, -0.25f, 0.25f, band);
                    SB(p, "ParapetCap", s, OSZ0, cb, pr + Parapet, pr + Parapet + 0.15f, -0.25f, 0.25f, band);
                }
                else SB(p, "ParapetCap", s, ca, cb, pr + Parapet, pr + Parapet + 0.15f, -0.25f, 0.25f, band);
                // dark floor bands: a thin stripe almost flush with the cladding (a deep one read as floor slabs
                // poking out of the walls), its top level with the balcony floors
                const float bandOut = 0.035f;
                float ua = s.alongX ? -HX - WT * 0.5f - bandOut : -HZ - WT * 0.5f, ub = -ua;
                for (int f = 1; f < Floors; f++)
                    SB(p, "FloorBand", s, ua, ub, Fy(f) - 0.45f, Fy(f) - 0.02f, 0.15f, 0.15f + bandOut, band);
                // pilasters at the interior wall junctions
                foreach (float j in s.alongX ? new[] { -WX, WX } : new[] { 0f })
                    SB(p, "Pilaster", s, j - 0.25f, j + 0.25f, Fy(1) + 0.15f, Fy(Floors) + Parapet, 0.15f, 0.35f, band);
            }

            // downpipes on the side walls by the corners (flush with the wall, inside the floor bands)
            for (int i = 0; i < 4; i++)
            {
                float x = i % 2 == 0 ? -HX - 0.24f : HX + 0.24f, z = i < 2 ? -HZ + 0.6f : HZ - 0.6f;
                float h = Fy(Floors) + Parapet;
                Prim(PrimitiveType.Cylinder, p, "Downpipe", new Vector3(x, h * 0.5f, z), new Vector3(0.18f, h * 0.5f, 0.18f), band, false);
            }

            var south = Sd('S');
            // the glazed centre section: vertical fins from the 2nd floor up to the parapet
            for (int i = 0; i <= 10; i++)
            {
                float x = Mathf.Lerp(-7.6f, 7.6f, i / 10f);
                SB(p, "Fin", south, x - 0.07f, x + 0.07f, Fy(1) - 0.45f, Fy(Floors) + Parapet, 0.15f, 0.85f, clad);
            }
            // roof canopy over the centre section carrying the name
            float rt = Fy(Floors);
            foreach (float x in new[] { -7.6f, 7.6f })
            foreach (float z in new[] { -13.6f, -8.2f })
                B(p, "CanopyPost", x - 0.15f, x + 0.15f, rt, rt + 2.9f, z - 0.15f, z + 0.15f, clad);
            B(p, "Canopy", -8.2f, 8.2f, rt + 2.9f, rt + 3.15f, -14.5f, -7.8f, band, false);
            B(p, "SignBoard", -8.2f, 8.2f, rt + 2.2f, rt + 3.15f, -14.75f, -14.5f, sign, false);
            SignText(p, new Vector3(0f, rt + 2.68f, -14.8f), Quaternion.identity, "MILLAT UMIDI UNIVERSITY", 0.115f,
                new Color(1f, 0.97f, 0.9f));
            // orange frame around the main entrance, with a light under it
            SB(p, "EntranceFrame", south, -3.85f, -3.55f, 0f, 3.45f, 0.15f, 2.2f, orange);
            SB(p, "EntranceFrame", south, -0.45f, -0.15f, 0f, 3.45f, 0.15f, 2.2f, orange);
            SB(p, "EntranceFrame", south, -3.85f, -0.15f, 3.15f, 3.45f, 0.15f, 2.2f, orange);
            var el = PointLight(p, "EntranceLight", SP(south, -2f, 2.9f, 1.4f), new Color(1f, 0.85f, 0.65f), 3.5f, 9f);
            Flicker(el, Util.LightFlicker.Mode.Broken);
            // facade floodlights from the plaza
            for (int i = -1; i <= 1; i += 2)
            {
                var go = new GameObject("FacadeLight");
                go.transform.SetParent(p, false);
                go.transform.localPosition = new Vector3(i * 12f, 0.4f, -HZ - 8f);
                go.transform.LookAt(new Vector3(i * 9f, rt * 0.7f, -HZ), Vector3.up);
                var l = go.AddComponent<Light>();
                l.type = LightType.Spot;
                l.color = new Color(0.78f, 0.86f, 1f);
                l.intensity = 16f;
                l.range = 30f;
                l.spotAngle = 64f;
                l.innerSpotAngle = 30f;
                l.shadows = LightShadows.None;
                Prim(PrimitiveType.Cube, p, "FloodlightBox", go.transform.localPosition, new Vector3(0.5f, 0.35f, 0.4f), metal, false,
                    Layers.Environment, go.transform.localEulerAngles);
            }
        }

        /// <summary>Ground floor: glass bays between dark piers (front and sides) or a solid back wall with
        /// high windows; the breach doors / windows are left open (their boards come from <see cref="Breach"/>).</summary>
        static void GroundHoles(Side s, List<Hole> holes)
        {
            var doors = BreachSpecs.Where(b => b.side == s.id).OrderBy(b => b.c).ToList();
            if (s.id == 'N')
            {
                foreach (var d in doors) holes.Add(OpenHole(d.c - d.w * 0.5f, d.c + d.w * 0.5f, 0f, d.h));
                var blockers = doors.Select(d => (d.c, d.w * 0.5f + 0.4f))
                    .Concat(new[] { (-WX, 0.25f), (-HeartX, 0.25f), (HeartX, 0.25f), (WX, 0.25f) }).ToList();
                for (float x = -22f; x <= 18.6f; x += 2.5f)
                    if (Clear(x, 0.8f, blockers))
                        holes.Add(GlassHole(x - 0.8f, x + 0.8f, 1.9f, 3.3f));
                return;
            }
            float[] piers = s.id == 'S'
                ? new[] { -23.75f, -20.6f, -WX, -7.6f, 7.6f, WX, 20.6f, 23.75f }
                : new[] { -13.45f, -9.5f, 0f, 9.5f, 13.45f };
            for (int i = 0; i + 1 < piers.Length; i++)
            {
                float l = piers[i] + 0.4f, r = piers[i + 1] - 0.4f, cur = l;
                foreach (var d in doors)
                {
                    if (d.c < l || d.c > r) continue;
                    float dl = d.c - d.w * 0.5f, dr = d.c + d.w * 0.5f;
                    if (dl - 0.3f - cur >= 0.6f) holes.Add(GlassHole(cur, dl - 0.3f, 0.45f, 3.55f));
                    holes.Add(OpenHole(dl, dr, 0f, d.h));
                    cur = dr + 0.3f;
                }
                if (r - cur >= 0.6f) holes.Add(GlassHole(cur, r, 0.45f, 3.55f));
            }
        }

        static void UpperHoles(Side s, int f, List<Hole> holes, List<Hole> boxes)
        {
            float y = Fy(f);
            var balconies = BalconiesOn(s.id, f).ToList();
            foreach (var b in balconies) holes.Add(OpenHole(b.c - 0.7f, b.c + 0.7f, y, y + 2.5f));
            var blockers = balconies.Select(b => (b.c, 1.9f)).ToList();
            int k = 0;
            switch (s.id)
            {
                case 'S':
                case 'N':
                {
                    if (s.id == 'S') holes.Add(GlassHole(-7.6f, 7.6f, y + 0.05f, y + 3.6f));
                    else blockers.Add((0f, 0.25f));
                    blockers.Add((-WX, 0.25f));
                    blockers.Add((WX, 0.25f));
                    var xs = s.id == 'S'
                        ? new[] { -22f, -19f, -16f, -13f, -10f, 10f, 13f, 16f, 19f, 22f }
                        : new[] { -22f, -19f, -16f, -13f, -10f, -7f, -4f, -1f, 2f, 5f, 8f, 11f, 14f, 17f };
                    foreach (float x in xs)
                    {
                        if (!Clear(x, 1f, blockers) || (s.id == 'N' && x + 1f > 19.6f)) continue;
                        var h = GlassHole(x - 1f, x + 1f, y + 0.9f, y + 2.9f);
                        holes.Add(h);
                        if ((k++ + f) % 3 == 0) boxes.Add(h);
                    }
                    break;
                }
                default:
                {
                    blockers.Add((0f, 0.3f));
                    for (float z = -12.5f; z <= 12.51f; z += 2.5f)
                    {
                        if (!Clear(z, 0.5f, blockers) || (s.id == 'E' && z + 0.5f > 8.4f)) continue;
                        var h = GlassHole(z - 0.5f, z + 0.5f, y + 0.5f, y + 3.1f);
                        holes.Add(h);
                        if ((k++ + f) % 4 == 1) boxes.Add(h);
                    }
                    break;
                }
            }
        }

        // ------------------------------------------------------------------ inside

        static void BuildInteriorWalls(Transform p)
        {
            for (int f = 0; f < Floors; f++)
            {
                float y0 = Fy(f), y1 = Fy(f + 1) - SlabT, dh = y0 + 2.6f;
                // wing walls
                Wall(p, "WingWall_W", false, -WX, IT, -IZ, IZ, y0, y1, wall, new List<Hole>
                {
                    OpenHole(-6.9f, -5.1f, y0, dh), OpenHole(2.1f, 3.9f, y0, dh),
                });
                Wall(p, "WingWall_E", false, WX, IT, -IZ, IZ, y0, y1, wall, new List<Hole>
                {
                    OpenHole(-6.9f, -5.1f, y0, dh), OpenHole(1.2f, 5.2f, y0, y0 + 3.0f),
                });
                Wall(p, "WingSplit_W", true, 0f, IT, -IX, -WX - IT * 0.5f, y0, y1, wall, null);
                Wall(p, "WingSplit_E", true, 0f, IT, WX + IT * 0.5f, IX, y0, y1, wall, null);
                // north rooms
                var north = f == 0
                    ? new List<Hole> { OpenHole(-10.5f, -8.9f, y0, dh), OpenHole(-1.5f, 1.5f, y0, y0 + 3f), OpenHole(8.9f, 10.5f, y0, dh) }
                    : new List<Hole> { OpenHole(-6.8f, -5.2f, y0, dh), OpenHole(5.2f, 6.8f, y0, dh) };
                Wall(p, "NorthWall", true, NZ, IT, -WX + IT * 0.5f, WX - IT * 0.5f, y0, y1, wall, north);
                if (f == 0)
                {
                    Wall(p, "HeartWall", false, -HeartX, IT, NZ + IT * 0.5f, IZ, y0, y1, wall, null);
                    Wall(p, "HeartWall", false, HeartX, IT, NZ + IT * 0.5f, IZ, y0, y1, wall, null);
                }
                else Wall(p, "RoomSplit", false, 0f, IT, NZ + IT * 0.5f, IZ, y0, y1, wall, null);
            }
        }

        static void BuildGalleries(Transform p)
        {
            for (int f = 1; f < Floors; f++)
            {
                float y = Fy(f);
                Rail(p, true, AZ0 - 0.08f, -AX - 0.1f, AX + 0.1f, y);
                Rail(p, true, AZ1 + 0.08f, -AX - 0.1f, AX + 0.1f, y);
                Rail(p, false, -AX - 0.08f, AZ0, AZ1, y);
                Rail(p, false, AX + 0.08f, AZ0, AZ1, y);
            }
        }

        // ------------------------------------------------------------------ stairs

        /// <summary>Walkable slope (an invisible collider) with visible steps and a sloped soffit under them.</summary>
        static void Flight(Transform p, float x0, float x1, float zStart, float zEnd, float yStart, float yEnd)
        {
            float run = Mathf.Abs(zEnd - zStart), rise = yEnd - yStart, dir = Mathf.Sign(zEnd - zStart);
            float len = Mathf.Sqrt(run * run + rise * rise);
            var rot = Quaternion.LookRotation(new Vector3(0f, rise, zEnd - zStart).normalized, Vector3.up);
            var up = rot * Vector3.up;
            var mid = new Vector3((x0 + x1) * 0.5f, (yStart + yEnd) * 0.5f, (zStart + zEnd) * 0.5f);
            ColliderOnly(p, "Ramp", mid - up * 0.1f + rot * Vector3.forward * -0.05f, rot, new Vector3(x1 - x0, 0.2f, len + 0.2f));
            Prim(PrimitiveType.Cube, p, "Soffit", mid - up * 0.32f, new Vector3(x1 - x0, 0.14f, len), concrete, false,
                Layers.Environment, rot.eulerAngles);
            const int steps = 12;
            float sr = rise / steps, sz = run / steps;
            for (int k = 0; k < steps; k++)
            {
                float top = yStart + (k + 0.5f) * sr;
                float za = zStart + dir * k * sz, zb = zStart + dir * (k + 1) * sz;
                B(p, "Step", x0, x1, top - 0.32f, top, Mathf.Min(za, zb), Mathf.Max(za, zb), tile, false);
                B(p, "Nosing", x0, x1, top - 0.03f, top + 0.008f, dir > 0 ? Mathf.Min(za, zb) : Mathf.Max(za, zb) - 0.06f,
                    dir > 0 ? Mathf.Min(za, zb) + 0.06f : Mathf.Max(za, zb), orange, false);
            }
        }

        static void BuildStairs(Transform p, Result r)
        {
            float top = Fy(Floors) + PentH;
            // core walls: west wall, the divider between the flights
            B(p, "CoreWall", SX0 - IT, SX0, 0f, top, SZ0, IZ, wall);
            B(p, "Divider", SDiv0, SDiv1, G, top, SZ0, SLand, wall);
            for (int f = 0; f < Floors; f++)
            {
                float y = Fy(f), mid = y + FloorH * 0.5f;
                Flight(p, SX0, SDiv0, SZ0, SLand, y, mid);
                B(p, "Landing", SX0, IX, mid - 0.2f, mid, SLand, IZ, tile);
                // glowing strips on the landing edge and along the divider: the stairs are easy to find
                B(p, "LedStrip", SX0, IX, mid - 0.2f, mid - 0.17f, SLand - 0.04f, SLand, panelOn, false);
                B(p, "LedStrip", SDiv0 - 0.02f, SDiv1 + 0.02f, y + 1.2f, y + 1.24f, SZ0, SLand, panelOn, false);
                Flight(p, SDiv1, IX, SLand, SZ0, mid, y + FloorH);
                RoomLight(p, (SX0 + IX) * 0.5f, 13.1f, y + FloorH - SlabT, f == 0, 8f);
                RoomLight(p, (SX0 + IX) * 0.5f, 9.4f, y + FloorH - SlabT, false, 7f);
                // floor number on the core wall
                SignText(p, new Vector3(SX0 + 0.02f, y + 2.2f, SZ0 + 0.6f), Quaternion.Euler(0f, 90f, 0f), $"{f + 1}-QAVAT", 0.05f,
                    new Color(1f, 0.55f, 0.15f));
            }

            // penthouse on the roof over the stairs (open: the stairs lead out onto the roof)
            float rt = Fy(Floors);
            B(p, "PentWall", HX - WT * 0.5f, HX + WT * 0.5f, rt + Parapet, top, SZ0 - 0.2f, HZ + WT * 0.5f, clad);
            B(p, "PentWall", SX0 - IT, HX + WT * 0.5f, rt + Parapet, top, HZ - WT * 0.5f, HZ + WT * 0.5f, clad);
            B(p, "PentLintel", SX0, IX, rt + 2.7f, top, SZ0 - 0.2f, SZ0, clad);
            B(p, "PentRoof", SX0 - IT - 0.1f, HX + 0.3f, top, top + 0.25f, SZ0 - 0.45f, HZ + 0.3f, band);
            Rail(p, true, SZ0 + 0.05f, SX0, SDiv0, rt);
            RoomLight(p, 22f, 11f, top, false, 7f);
            SignText(p, new Vector3((SX0 + IX) * 0.5f, rt + 2.95f, SZ0 - 0.23f), Quaternion.identity, "TOM", 0.06f, new Color(1f, 0.55f, 0.15f));
        }

        // ------------------------------------------------------------------ outside stair

        const float OSX0 = 25f, OSMid0 = 26.4f, OSMid1 = 26.6f, OSX1 = 28f;   // lanes of the outside stair (east)
        const float OSZ0 = 6.2f, OSZ1 = 12.2f;                                // flight run

        /// <summary>Sloped handrail: posts, a rail and an invisible guard (Glass layer: blocks players, not bullets).</summary>
        static void SlopedRail(Transform p, float x, float zA, float zB, float yA, float yB)
        {
            var a = new Vector3(x, yA + 1f, zA);
            var b = new Vector3(x, yB + 1f, zB);
            var d = b - a;
            var rot = Quaternion.LookRotation(d.normalized, Vector3.up);
            Prim(PrimitiveType.Cube, p, "HandRail", (a + b) * 0.5f, new Vector3(0.06f, 0.06f, d.magnitude), orange, false, Layers.Environment,
                rot.eulerAngles);
            ColliderOnly(p, "RailGuard", (a + b) * 0.5f - Vector3.up * 0.45f, rot, new Vector3(0.06f, 1f, d.magnitude), Layers.Glass);
            for (int k = 0; k <= 4; k++)
            {
                float t = k / 4f;
                var q = Vector3.Lerp(a, b, t);
                B(p, "RailPost", x - 0.025f, x + 0.025f, q.y - 1f, q.y, q.z - 0.025f, q.z + 0.025f, metal, false);
            }
        }

        /// <summary>A steel switchback stair outside the east wall, from the ground up to the roof, so the
        /// players can go out and up without the inside stairs. A navmesh seal at its foot keeps zombies off.</summary>
        static void BuildOutsideStair(Transform p)
        {
            float rt = Fy(Floors);
            for (int f = 0; f < Floors; f++)
            {
                float yS = f == 0 ? 0f : Fy(f), yE = Fy(f + 1), mid = (yS + yE) * 0.5f;
                // up along the wall-side lane, turn on the north landing, back up along the outer lane
                Flight(p, OSX0, OSMid0, OSZ0, OSZ1, yS, mid);
                Flight(p, OSMid1, OSX1, OSZ1, OSZ0, mid, yE);
                B(p, "OutLanding", OSX0 - 0.1f, OSX1 + 0.1f, mid - 0.2f, mid, OSZ1, OSZ1 + 1.6f, metal);
                B(p, "OutLanding", OSX0 - 0.1f, OSX1 + 0.1f, yE - 0.2f, yE, OSZ0 - 1.6f, OSZ0, metal);
                B(p, "Stringer", OSMid0, OSMid1, yS, yE, OSZ0, OSZ1, orange);
                SlopedRail(p, OSX0 - 0.05f, OSZ0, OSZ1, yS, mid);
                SlopedRail(p, OSX1 + 0.05f, OSZ1, OSZ0, mid, yE);
                Rail(p, true, OSZ1 + 1.55f, OSX0 - 0.1f, OSX1 + 0.1f, mid);
                Rail(p, false, OSX1 + 0.05f, OSZ1, OSZ1 + 1.6f, mid);
                Rail(p, false, OSX0 - 0.15f, OSZ1, OSZ1 + 1.6f, mid);
                if (f < Floors - 1)
                {
                    Rail(p, true, OSZ0 - 1.55f, OSX0 - 0.1f, OSX1 + 0.1f, yE);
                    Rail(p, false, OSX0 - 0.15f, OSZ0 - 1.6f, OSZ0, yE);
                }
                Rail(p, false, OSX1 + 0.05f, OSZ0 - 1.6f, OSZ0, yE);
                var l = PointLight(p, "OutStairLight", new Vector3(OSX1 - 0.3f, mid + 2.4f, OSZ1 + 0.8f), new Color(1f, 0.78f, 0.5f), 3f, 8f);
                l.shadows = LightShadows.None;
            }
            // steel columns under the landings
            foreach (float z in new[] { OSZ0 - 1.5f, OSZ0 - 0.1f, OSZ1 + 0.1f, OSZ1 + 1.5f })
            foreach (float x in new[] { OSX0, OSX1 })
                B(p, "Column", x - 0.09f, x + 0.09f, 0f, z < OSZ0 ? rt - 0.2f : Fy(Floors - 1) + FloorH * 0.5f - 0.2f, z - 0.09f, z + 0.09f, orange);
            // the top landing reaches over the gap and through the parapet onto the roof
            B(p, "RoofBridge", HX - WT * 0.5f, OSX0 - 0.1f, rt - 0.2f, rt, OSZ0 - 1.6f, OSZ0, metal);
            SignText(p, new Vector3(OSX1 + 0.12f, 2.6f, (OSZ0 + OSZ1) * 0.5f), Quaternion.Euler(0f, -90f, 0f), "TOMGA ZINA", 0.05f,
                new Color(1f, 0.55f, 0.15f));
            // zombies must not climb it (and walk down the inside stairs): seal its foot for the navmesh
            var seal = new GameObject("OutsideStairSeal");
            seal.transform.SetParent(p, false);
            seal.transform.localPosition = new Vector3((OSX0 + OSMid0) * 0.5f, 0.75f, OSZ0 + 0.2f);
            var o = seal.AddComponent<NavMeshObstacle>();
            o.shape = NavMeshObstacleShape.Box;
            o.size = new Vector3(OSMid0 - OSX0 + 1.2f, 1.5f, 2.6f);
            o.carving = true;
            o.carveOnlyStationary = true;
        }

        // ------------------------------------------------------------------ roof

        static void BuildRoofTop(Transform p)
        {
            float rt = Fy(Floors);
            B(p, "AcUnit", -8f, -5.6f, rt, rt + 1.2f, 8f, 9.6f, metal);
            B(p, "AcUnit", -4f, -1.6f, rt, rt + 1.2f, 8f, 9.6f, metal);
            B(p, "AcUnit", 2f, 4.4f, rt, rt + 1.2f, 8f, 9.6f, metal);
            Prim(PrimitiveType.Cylinder, p, "WaterTank", new Vector3(9f, rt + 1.1f, 10.5f), new Vector3(2.4f, 1.1f, 2.4f), metal, true);
            B(p, "Duct", -16f, -6f, rt, rt + 0.6f, 5.5f, 6.2f, metal);
            // the roof's own lights (power) by the four turret corners
            foreach (var m in RoofMounts)
            {
                var l = PointLight(p, "RoofLight", new Vector3(m.x * 0.85f, rt + 2.6f, m.z * 0.8f), new Color(1f, 0.85f, 0.65f), 3.2f, 11f);
                PowerLights.Add(l);
            }
        }

        // ------------------------------------------------------------------ balconies and turret mounts

        static void BuildBalconies(Transform p, Result r, BuildableDefinition mg)
        {
            foreach (var (id, f, c) in BalconySpecs)
            {
                var s = Sd(id);
                float y = Fy(f);
                SB(p, "BalconySlab", s, c - 1.6f, c + 1.6f, y - 0.25f, y, 0.15f, 2.0f, tile, true);
                // railing: front and both ends
                if (s.alongX)
                {
                    Rail(p, true, s.c + s.sign * 1.95f, c - 1.6f, c + 1.6f, y);
                    Rail(p, false, c - 1.55f, s.c + s.sign * 0.15f, s.c + s.sign * 1.95f, y);
                    Rail(p, false, c + 1.55f, s.c + s.sign * 0.15f, s.c + s.sign * 1.95f, y);
                }
                else
                {
                    Rail(p, false, s.c + s.sign * 1.95f, c - 1.6f, c + 1.6f, y);
                    Rail(p, true, c - 1.55f, s.c + s.sign * 0.15f, s.c + s.sign * 1.95f, y);
                    Rail(p, true, c + 1.55f, s.c + s.sign * 0.15f, s.c + s.sign * 1.95f, y);
                }
                // the orange box around it
                SB(p, "BalconyFrame", s, c - 1.85f, c - 1.6f, y - 0.5f, y + 3.4f, 0.15f, 2.15f, orange, true);
                SB(p, "BalconyFrame", s, c + 1.6f, c + 1.85f, y - 0.5f, y + 3.4f, 0.15f, 2.15f, orange, true);
                SB(p, "BalconyFrame", s, c - 1.85f, c + 1.85f, y + 3.1f, y + 3.4f, 0.15f, 2.15f, orange);
                SB(p, "BalconyFrame", s, c - 1.85f, c + 1.85f, y - 0.5f, y - 0.25f, 0.15f, 2.15f, orange);
                var lamp = PointLight(p, "BalconyLight", SP(s, c, y + 2.9f, 1f), new Color(1f, 0.8f, 0.55f), 1.6f, 6f);
                lamp.enabled = false;
                PowerLights.Add(lamp);
                Mount(r, mg, SP(s, c, y, 1.05f), Quaternion.LookRotation(SN(s)), $"{f + 1}-qavat balkoni", $"Mount_{id}{f + 1}_{c:0}");
            }
            float rt = Fy(Floors);
            foreach (var m in RoofMounts)
            {
                var dir = new Vector3(Mathf.Sign(m.x), 0f, Mathf.Sign(m.z));
                Mount(r, mg, new Vector3(m.x, rt, m.z), Quaternion.LookRotation(dir), "Tom burchagi", $"Mount_Roof_{m.x:0}_{m.z:0}");
            }
        }

        static void Mount(Result r, BuildableDefinition mg, Vector3 pos, Quaternion rot, string placeName, string name)
        {
            var go = NetRoot(name, pos, rot);
            var t = go.transform;
            var pad = new GameObject("EmptyPad");
            pad.transform.SetParent(t, false);
            Prim(PrimitiveType.Cylinder, pad.transform, "Pad", new Vector3(0f, 0.02f, 0f), new Vector3(1.2f, 0.02f, 1.2f), padMat, false);
            Prim(PrimitiveType.Cube, pad.transform, "Arrow", new Vector3(0f, 0.045f, 0.35f), new Vector3(0.18f, 0.02f, 0.5f), band, false);
            Prim(PrimitiveType.Cube, pad.transform, "Post", new Vector3(-0.55f, 0.45f, -0.45f), new Vector3(0.06f, 0.9f, 0.06f), pole, false);
            Prim(PrimitiveType.Cube, pad.transform, "Plate", new Vector3(-0.55f, 0.9f, -0.45f), new Vector3(0.36f, 0.22f, 0.04f), padMat, false);
            var pt = Point(t, new Vector3(0f, 0.7f, 0f));
            var tm = go.AddComponent<TurretMount>();
            Ser.Edit(tm, so =>
            {
                so.Ref("turret", mg);
                so.Int("cost", 150);
                so.Str("placeName", placeName);
                so.Ref("emptyVisual", pad);
                so.Ref("point", pt);
                so.Num("useRange", 2.6f);
            });
            NoStatic(go);
            r.mounts.Add(tm);
        }

        // ------------------------------------------------------------------ rooms

        static void Desks(Transform p, float x0, float x1, float z0, float z1, float y, float dx = 2.8f, float dz = 2.3f)
        {
            for (float x = x0 + 1.6f; x <= x1 - 1.6f; x += dx)
            for (float z = z0 + 1.6f; z <= z1 - 1.6f; z += dz)
            {
                B(p, "DeskTop", x - 0.65f, x + 0.65f, y + 0.7f, y + 0.76f, z - 0.32f, z + 0.32f, wood);
                B(p, "DeskLegs", x - 0.6f, x + 0.6f, y, y + 0.7f, z + 0.22f, z + 0.27f, metal, false);
                B(p, "ChairSeat", x - 0.22f, x + 0.22f, y + 0.42f, y + 0.47f, z - 0.75f, z - 0.35f, carBlue, false);
                B(p, "ChairBack", x - 0.22f, x + 0.22f, y + 0.47f, y + 0.9f, z - 0.78f, z - 0.74f, carBlue, false);
            }
        }

        /// <summary>Desks and a board on one wall (x0..z1 are the room's wall faces).</summary>
        static void Classroom(Transform p, float x0, float x1, float z0, float z1, int f, char boardWall)
        {
            float y = Fy(f), ceil = Fy(f + 1) - SlabT;
            Desks(p, x0 + (boardWall == 'W' ? 1.2f : 0f), x1 - (boardWall == 'E' ? 1.2f : 0f),
                z0 + (boardWall == 'S' ? 1.2f : 0f), z1 - (boardWall == 'N' ? 1.2f : 0f), y);
            float cx = (x0 + x1) * 0.5f, cz = (z0 + z1) * 0.5f;
            switch (boardWall)
            {
                case 'N': B(p, "Board", cx - 2f, cx + 2f, y + 1f, y + 2.3f, z1 - 0.08f, z1 - 0.02f, board, false); break;
                case 'S': B(p, "Board", cx - 2f, cx + 2f, y + 1f, y + 2.3f, z0 + 0.02f, z0 + 0.08f, board, false); break;
                case 'W': B(p, "Board", x0 + 0.02f, x0 + 0.08f, y + 1f, y + 2.3f, cz - 2f, cz + 2f, board, false); break;
                default: B(p, "Board", x1 - 0.08f, x1 - 0.02f, y + 1f, y + 2.3f, cz - 2f, cz + 2f, board, false); break;
            }
            RoomLight(p, cx, cz, ceil, f == 0 || f == 2);
        }

        static void BuildRooms(Transform p, Result r)
        {
            // ground floor
            float y = Fy(0), ceil = Fy(1) - SlabT;
            // library (west, front): shelves
            for (float z = -12.6f; z <= -2f; z += 2.6f)
            {
                B(p, "Shelf", -22.8f, -15.2f, y, y + 2.1f, z - 0.25f, z + 0.25f, crate);
                for (int k = 1; k <= 3; k++)
                    B(p, "Books", -22.6f, -15.4f, y + k * 0.55f, y + k * 0.55f + 0.32f, z - 0.3f, z + 0.3f, k % 2 == 0 ? carRed : carBlue, false);
            }
            RoomLight(p, -18f, -7f, ceil, true);
            // cafeteria (west, back): long tables
            for (float z = 2.5f; z <= 11.5f; z += 3f)
            {
                B(p, "Table", -21.5f, -14.5f, y + 0.72f, y + 0.78f, z - 0.5f, z + 0.5f, wood);
                B(p, "Bench", -21.5f, -14.5f, y + 0.42f, y + 0.47f, z - 0.95f, z - 0.7f, wood, false);
                B(p, "Bench", -21.5f, -14.5f, y + 0.42f, y + 0.47f, z + 0.7f, z + 0.95f, wood, false);
            }
            RoomLight(p, -18f, 7f, ceil, true);
            // classroom (east, front)
            Classroom(p, WX + 0.1f, IX, -IZ, -0.1f, 0, 'N');
            // stair hall (east, back): benches and plant pots
            B(p, "HallBench", 13.5f, 14.1f, y, y + 0.45f, 7f, 11f, wood);
            Prim(PrimitiveType.Cylinder, p, "PlantPot", new Vector3(18.6f, y + 0.4f, 1.2f), new Vector3(0.7f, 0.4f, 0.7f), concrete, true);
            Prim(PrimitiveType.Sphere, p, "Plant", new Vector3(18.6f, y + 1.15f, 1.2f), new Vector3(1.1f, 1f, 1.1f), leavesDark, false);
            RoomLight(p, 16f, 4f, ceil, true);
            // storage rooms either side of the heart room
            var rng = new System.Random(5);
            CrateStack(p, new Vector3(-10.5f, y, 12.2f), rng);
            CrateStack(p, new Vector3(-9f, y, 9.2f), rng);
            CrateStack(p, new Vector3(9.5f, y, 12.4f), rng);
            RoomLight(p, -9.7f, 10f, ceil, false);
            RoomLight(p, 9.7f, 10f, ceil, false);
            // the generator room
            RoomLight(p, -3.5f, 8.2f, ceil, true);
            RoomLight(p, 3.5f, 12.6f, ceil, false);
            // lobby: lamps under the galleries, a reception desk, carpet runner to the heart room
            RoomLight(p, -7f, -12.7f, ceil, true);
            RoomLight(p, 7f, -12.7f, ceil, false);
            RoomLight(p, -11.2f, -2f, ceil, false);
            RoomLight(p, 11.2f, -2f, ceil, true);
            RoomLight(p, 0f, 5.2f, ceil, true);
            B(p, "Reception", 5.5f, 9f, y, y + 1.1f, 4.6f, 5.4f, wood);
            B(p, "Carpet", -1.2f, 1.2f, y, y + 0.01f, -13.8f, 6.3f, carpet, false);

            // upper floors
            for (int f = 1; f < Floors; f++)
            {
                y = Fy(f);
                ceil = Fy(f + 1) - SlabT;
                Classroom(p, -IX, -WX - 0.1f, -IZ, -0.1f, f, 'N');
                Classroom(p, -IX, -WX - 0.1f, 0.1f, IZ, f, 'S');
                Classroom(p, WX + 0.1f, IX, -IZ, -0.1f, f, 'N');
                if (f > 1)
                {
                    Classroom(p, -WX + 0.1f, -0.1f, NZ + 0.1f, IZ, f, 'E');
                    Classroom(p, 0.1f, WX - 0.1f, NZ + 0.1f, IZ, f, 'W');
                }
                // galleries and the stair hall
                RoomLight(p, -6f, -12.7f, ceil, f == 2);
                RoomLight(p, 6f, -12.7f, ceil, false);
                RoomLight(p, 0f, 5.2f, ceil, false);
                RoomLight(p, -11.2f, -4f, ceil, false);
                RoomLight(p, 11.2f, -4f, ceil, f == 1);
                RoomLight(p, 16f, 4f, ceil, false);
                B(p, "HallBench", 13.5f, 14.1f, y, y + 0.45f, 7f, 10f, wood);
            }

            BuildArmory(p, r);
            BuildMedBay(p, r);
        }

        // ------------------------------------------------------------------ furniture

        /// <summary>Things on every floor's galleries: lockers along the wing walls, benches and plants by the
        /// front windows, vending machines, a water cooler and notice boards by the north rooms, extra lights.</summary>
        static void BuildFurniture(Transform p)
        {
            var rng = new System.Random(31);
            Material[] lockerColours = { carBlue, orange, metal };
            for (int f = 0; f < Floors; f++)
            {
                float y = Fy(f), ceil = Fy(f + 1) - SlabT;
                // brighter galleries: more lamps over the walkways around the atrium
                RoomLight(p, -11.2f, 1.6f, ceil, false, 8f);
                RoomLight(p, 11.2f, -9f, ceil, false, 8f);
                RoomLight(p, -11.2f, -9f, ceil, false, 8f);
                RoomLight(p, 0f, -12.7f, ceil, false, 8f);
                if (f == 0) continue; // the ground floor is the lobby (tree, reception, carpet)

                // lockers on both wing walls, clear of the doors
                foreach (float sign in new[] { -1f, 1f })
                foreach (var (z0, z1) in new[] { (-11.2f, -7.4f), (-4.6f, 0.8f) })
                {
                    float xi = sign * (WX - IT * 0.5f), xo = sign * (WX - IT * 0.5f - 0.45f);
                    var lockerMat = lockerColours[rng.Next(lockerColours.Length)];
                    B(p, "Lockers", Mathf.Min(xi, xo), Mathf.Max(xi, xo), y, y + 1.9f, z0, z1, lockerMat);
                    for (float z = z0 + 0.45f; z < z1 - 0.1f; z += 0.45f)
                        B(p, "LockerSeam", Mathf.Min(xi, xo) - 0.01f, Mathf.Max(xi, xo) + 0.01f, y + 0.05f, y + 1.85f, z - 0.01f, z + 0.01f, band,
                            false);
                }
                // benches and plants by the front windows
                foreach (float x in new[] { -6.2f, 6.2f })
                {
                    B(p, "Bench", x - 0.9f, x + 0.9f, y + 0.42f, y + 0.48f, -13.75f, -13.25f, wood);
                    B(p, "BenchLeg", x - 0.85f, x - 0.75f, y, y + 0.42f, -13.7f, -13.3f, metal, false);
                    B(p, "BenchLeg", x + 0.75f, x + 0.85f, y, y + 0.42f, -13.7f, -13.3f, metal, false);
                }
                foreach (float x in new[] { -2.8f, 2.8f, -8f, 8f })
                {
                    Prim(PrimitiveType.Cylinder, p, "PlantPot", new Vector3(x, y + 0.35f, -13.35f), new Vector3(0.6f, 0.35f, 0.6f), orange, true);
                    Prim(PrimitiveType.Sphere, p, "Plant", new Vector3(x, y + 1.05f, -13.35f), new Vector3(0.95f, 0.9f, 0.95f), leavesDark, false);
                }
                // vending machines, a water cooler and notice boards by the north rooms
                foreach (var (x, m) in new[] { (-10.9f, carRed), (-9.8f, carBlue), (9.8f, carRed), (10.9f, orange) })
                {
                    B(p, "Vending", x - 0.5f, x + 0.5f, y, y + 1.95f, NZ - IT * 0.5f - 0.75f, NZ - IT * 0.5f, m);
                    B(p, "VendingScreen", x - 0.4f, x + 0.2f, y + 0.6f, y + 1.75f, NZ - IT * 0.5f - 0.77f, NZ - IT * 0.5f - 0.75f, screenMat, false);
                }
                B(p, "Cooler", -2.9f, -2.5f, y, y + 1.1f, NZ - IT * 0.5f - 0.4f, NZ - IT * 0.5f, carWhite);
                Prim(PrimitiveType.Cylinder, p, "CoolerBottle", new Vector3(-2.7f, y + 1.3f, NZ - IT * 0.5f - 0.2f), new Vector3(0.28f, 0.2f, 0.28f),
                    glassClear, false);
                B(p, "NoticeBoard", -1.6f, 1.6f, y + 1.2f, y + 2.2f, NZ - IT * 0.5f - 0.04f, NZ - IT * 0.5f, crate, false);
                for (int k = 0; k < 5; k++)
                {
                    float x = R(rng, -1.4f, 1.2f), yy = R(rng, 1.3f, 1.95f);
                    B(p, "Notice", x, x + 0.25f, y + yy, y + yy + 0.3f, NZ - IT * 0.5f - 0.05f, NZ - IT * 0.5f - 0.04f,
                        k % 2 == 0 ? carWhite : paint, false);
                }
            }
        }

        static RoomLock LockedDoor(Result r, string name, string roomName, float x, int f, int cost, string message, string plate)
        {
            float y = Fy(f);
            var go = NetRoot(name, new Vector3(x, y, NZ), Quaternion.identity);
            var t = go.transform;
            var door = new GameObject("Door");
            door.transform.SetParent(t, false);
            door.layer = Layers.Barrier;
            var bc = door.AddComponent<BoxCollider>();
            bc.center = new Vector3(0f, 1.3f, 0f);
            bc.size = new Vector3(1.6f, 2.6f, 0.12f);
            Prim(PrimitiveType.Cube, door.transform, "Panel", new Vector3(0f, 1.3f, 0f), new Vector3(1.58f, 2.58f, 0.08f), gateMat, false,
                Layers.Barrier);
            Prim(PrimitiveType.Cube, door.transform, "Stripe", new Vector3(0f, 1.3f, -0.05f), new Vector3(1.58f, 0.3f, 0.02f), orange, false,
                Layers.Barrier);
            Prim(PrimitiveType.Cube, door.transform, "Lock", new Vector3(0.6f, 1.05f, -0.07f), new Vector3(0.14f, 0.22f, 0.04f), padMat, false,
                Layers.Barrier);
            var obs = new GameObject("Seal");
            obs.transform.SetParent(t, false);
            obs.transform.localPosition = new Vector3(0f, 1f, 0.2f);
            var o = obs.AddComponent<NavMeshObstacle>();
            o.shape = NavMeshObstacleShape.Box;
            o.size = new Vector3(1.8f, 2f, 0.8f);
            o.carving = true;
            o.carveOnlyStationary = true;
            var pt = Point(t, new Vector3(0f, 1.2f, -0.6f));
            // the room name over the door (gallery side)
            var plateGo = Prim(PrimitiveType.Cube, t, "NamePlate", new Vector3(0f, 2.95f, -0.14f), new Vector3(2.2f, 0.4f, 0.04f), sign, false);
            SignText(t, new Vector3(0f, 2.95f, -0.17f), Quaternion.identity, plate, 0.032f, Color.white);
            plateGo.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            var rl = go.AddComponent<RoomLock>();
            Ser.Edit(rl, so =>
            {
                so.Str("roomName", roomName);
                so.Int("cost", cost);
                so.Str("unlockMessage", message);
                so.Ref("door", door);
                so.Ref("obstacle", o);
                so.Ref("point", pt);
                so.Num("useRange", 2.6f);
            });
            NoStatic(go);
            r.locks.Add(rl);
            return rl;
        }

        static void BuildArmory(Transform p, Result r)
        {
            const int f = 1;
            float y = Fy(f), ceil = Fy(f + 1) - SlabT;
            var rl = LockedDoor(r, "ArmoryDoor", "Qurolxona", -6f, f, 300, "Avtomat bepul, pulemyot va granatalar sotiladi.", "QUROLXONA");
            RoomLight(p, -6f, 10f, ceil, true);
            // gun rack against the north wall
            var gun = NetRoot("Armory_Guns", new Vector3(-6f, y, 13f), Quaternion.identity);
            var gt = gun.transform;
            Prim(PrimitiveType.Cube, gt, "Rack", new Vector3(0f, 1.1f, 0.3f), new Vector3(3.2f, 2.2f, 0.4f), steelPlate, true);
            for (int i = 0; i < 6; i++)
            {
                float x = -1.25f + i * 0.5f;
                Prim(PrimitiveType.Cube, gt, "Rifle", new Vector3(x, 1.2f, 0.04f), new Vector3(0.08f, 1.1f, 0.12f), mullion, false,
                    Layers.Environment, new Vector3(0f, 0f, 4f));
                Prim(PrimitiveType.Cube, gt, "Mag", new Vector3(x, 0.95f, -0.04f), new Vector3(0.06f, 0.22f, 0.12f), carBlack, false);
            }
            Prim(PrimitiveType.Cube, gt, "Light", new Vector3(0f, 2.3f, 0.05f), new Vector3(2.8f, 0.06f, 0.1f), screenMat, false);
            var gp = Point(gt, new Vector3(0f, 1.1f, -0.7f));
            var gr = gun.AddComponent<ArmoryRack>();
            Ser.Edit(gr, so =>
            {
                so.Enum("kind", (int)ArmoryRack.Kind.Guns);
                so.Ref("roomLock", rl);
                so.Ref("point", gp);
                so.Num("useRange", 2.4f);
            });
            NoStatic(gun);
            r.racks.Add(gr);
            // grenade crates against the west wall
            var gren = NetRoot("Armory_Grenades", new Vector3(-WX + 1f, y, 10f), Quaternion.identity);
            var nt = gren.transform;
            Prim(PrimitiveType.Cube, nt, "Crate", new Vector3(0f, 0.35f, 0f), new Vector3(0.8f, 0.7f, 1.6f), crate, true);
            Prim(PrimitiveType.Cube, nt, "Crate2", new Vector3(0.05f, 0.95f, 0.1f), new Vector3(0.7f, 0.5f, 1.2f), crate, true);
            for (int i = 0; i < 5; i++)
                Prim(PrimitiveType.Sphere, nt, "Grenade", new Vector3(0f, 1.28f, -0.4f + i * 0.2f), Vector3.one * 0.14f, turretOlive(), false);
            var np = Point(nt, new Vector3(0.9f, 1f, 0f));
            var gr2 = gren.AddComponent<ArmoryRack>();
            Ser.Edit(gr2, so =>
            {
                so.Enum("kind", (int)ArmoryRack.Kind.Grenades);
                so.Ref("roomLock", rl);
                so.Ref("point", np);
                so.Num("useRange", 2.4f);
            });
            NoStatic(gren);
            r.racks.Add(gr2);
            // ammo boxes
            B(p, "AmmoBox", -3f, -1.8f, y, y + 0.5f, 12.4f, 13.2f, turretOlive());
            B(p, "AmmoBox", -2.6f, -1.6f, y + 0.5f, y + 0.9f, 12.5f, 13.1f, turretOlive());
        }

        static Material turretOlive() => EditorMaterials.Lit("TurretOlive", new Color(0.3f, 0.34f, 0.22f), 0.35f, 0.5f);

        static void BuildMedBay(Transform p, Result r)
        {
            const int f = 1;
            float y = Fy(f), ceil = Fy(f + 1) - SlabT;
            var rl = LockedDoor(r, "MedBayDoor", "Tibbiyot xonasi", 6f, f, 200, "U yerda turgan o'yinchi sog'ayadi.", "TIBBIYOT");
            RoomLight(p, 6f, 10f, ceil, true);
            for (int i = 0; i < 3; i++)
            {
                float x = 2.2f + i * 3.4f;
                B(p, "Bed", x - 0.5f, x + 0.5f, y + 0.45f, y + 0.65f, 11.4f, 13.4f, bedMat);
                B(p, "BedFrame", x - 0.5f, x + 0.5f, y, y + 0.45f, 11.4f, 13.4f, pole, false);
                B(p, "Pillow", x - 0.35f, x + 0.35f, y + 0.65f, y + 0.75f, 12.9f, 13.3f, bedMat, false);
            }
            B(p, "Cabinet", 11.2f, 12.1f, y, y + 1.9f, 7.2f, 9.4f, bedMat);
            B(p, "CrossV", 5.8f, 6.2f, y + 2f, y + 3f, IZ - 0.06f, IZ - 0.02f, redCross, false);
            B(p, "CrossH", 5.5f, 6.5f, y + 2.3f, y + 2.7f, IZ - 0.06f, IZ - 0.02f, redCross, false);
            var go = new GameObject("MedBay");
            go.transform.SetParent(p, false);
            go.transform.position = new Vector3(6.2f, y, 10.1f);
            var glow = PointLight(go.transform, "HealGlow", new Vector3(0f, 2.6f, 0f), new Color(0.35f, 1f, 0.55f), 2.2f, 8f);
            glow.enabled = false;
            var mb = go.AddComponent<MedBay>();
            Ser.Edit(mb, so =>
            {
                so.Ref("roomLock", rl);
                so.Vec("size", new Vector3(11.8f, 3.5f, 7.1f));
                so.Ref("glow", glow);
            });
            GameObjectUtility.SetStaticEditorFlags(go, 0);
            r.medBay = mb;
        }

        // ------------------------------------------------------------------ breaches

        static void BuildBreaches(Result r)
        {
            int i = 0;
            foreach (var spec in BreachSpecs)
            {
                var s = Sd(spec.side);
                var go = NetRoot($"Breach_{i++}_{spec.side}", SP(s, spec.c, 0f), Quaternion.LookRotation(SN(s)));
                var t = go.transform;
                float w = spec.w, h = spec.h;
                var health = go.AddComponent<Health>();
                Ser.Edit(health, so =>
                {
                    so.Num("maxHp", Breach.LevelHp[0]);
                    so.Enum("team", (int)Team.Defenders);
                });

                var bar = new GameObject("Barrier");
                bar.transform.SetParent(t, false);
                // doors let the players in and out; windows stay shut for everybody
                bar.layer = spec.name.Contains("eshik") ? Layers.Door : Layers.Barrier;
                var bc = bar.AddComponent<BoxCollider>();
                bc.center = new Vector3(0f, h * 0.5f, 0f);
                bc.size = new Vector3(w, h, 0.3f);
                var seal = new GameObject("Seal");
                seal.transform.SetParent(t, false);
                seal.transform.localPosition = new Vector3(0f, 1f, 0f);
                var o = seal.AddComponent<NavMeshObstacle>();
                o.shape = NavMeshObstacleShape.Box;
                o.size = new Vector3(w + 0.4f, 2f, 1.0f);
                o.carving = true;
                o.carveOnlyStationary = true;

                // level 1: planks nailed across
                var planks = new GameObject("Planks");
                planks.transform.SetParent(t, false);
                var rng = new System.Random(i * 13);
                int rows = Mathf.RoundToInt(h / 0.55f);
                for (int k = 0; k < rows; k++)
                {
                    float yy = 0.3f + k * (h - 0.5f) / Mathf.Max(1, rows - 1);
                    Prim(PrimitiveType.Cube, planks.transform, "Plank", new Vector3(R(rng, -0.08f, 0.08f), yy, 0.22f),
                        new Vector3(w + 0.5f, 0.24f, 0.06f), crate, false, Layers.Environment, new Vector3(0f, 0f, R(rng, -9f, 9f)));
                }
                Prim(PrimitiveType.Cube, planks.transform, "Batten", new Vector3(-w * 0.3f, h * 0.5f, 0.27f), new Vector3(0.18f, h, 0.05f), crate,
                    false);
                Prim(PrimitiveType.Cube, planks.transform, "Batten", new Vector3(w * 0.3f, h * 0.5f, 0.27f), new Vector3(0.18f, h, 0.05f), crate,
                    false);
                // level 2: rolling metal shutter
                var shut = new GameObject("Shutter");
                shut.transform.SetParent(t, false);
                Prim(PrimitiveType.Cube, shut.transform, "Curtain", new Vector3(0f, h * 0.5f, 0.2f), new Vector3(w + 0.1f, h, 0.06f), shutter,
                    false);
                Prim(PrimitiveType.Cube, shut.transform, "Box", new Vector3(0f, h + 0.18f, 0.3f), new Vector3(w + 0.4f, 0.36f, 0.4f), band, false);
                Prim(PrimitiveType.Cube, shut.transform, "RailL", new Vector3(-w * 0.5f - 0.1f, h * 0.5f, 0.22f), new Vector3(0.1f, h, 0.12f),
                    band, false);
                Prim(PrimitiveType.Cube, shut.transform, "RailR", new Vector3(w * 0.5f + 0.1f, h * 0.5f, 0.22f), new Vector3(0.1f, h, 0.12f),
                    band, false);
                Prim(PrimitiveType.Cube, shut.transform, "Handle", new Vector3(0f, 0.25f, 0.25f), new Vector3(0.5f, 0.06f, 0.06f), orange, false);
                // level 3: welded steel plate with braces
                var steel = new GameObject("Steel");
                steel.transform.SetParent(t, false);
                Prim(PrimitiveType.Cube, steel.transform, "Plate", new Vector3(0f, h * 0.5f, 0.22f), new Vector3(w + 0.3f, h + 0.1f, 0.1f),
                    steelPlate, false);
                float diag = Mathf.Atan2(h, w) * Mathf.Rad2Deg;
                float dl = Mathf.Sqrt(w * w + h * h);
                Prim(PrimitiveType.Cube, steel.transform, "Brace", new Vector3(0f, h * 0.5f, 0.3f), new Vector3(dl, 0.16f, 0.08f), mullion,
                    false, Layers.Environment, new Vector3(0f, 0f, diag));
                Prim(PrimitiveType.Cube, steel.transform, "Brace", new Vector3(0f, h * 0.5f, 0.3f), new Vector3(dl, 0.16f, 0.08f), mullion,
                    false, Layers.Environment, new Vector3(0f, 0f, -diag));
                Prim(PrimitiveType.Cube, steel.transform, "Bar", new Vector3(0f, h * 0.5f, 0.3f), new Vector3(w + 0.3f, 0.2f, 0.09f), mullion,
                    false);
                // broken: splinters left in the frame and boards on the floor
                var broken = new GameObject("Broken");
                broken.transform.SetParent(t, false);
                Prim(PrimitiveType.Cube, broken.transform, "Splinter", new Vector3(-w * 0.5f + 0.15f, h * 0.6f, 0.2f),
                    new Vector3(0.6f, 0.2f, 0.05f), crate, false, Layers.Environment, new Vector3(0f, 0f, -35f));
                Prim(PrimitiveType.Cube, broken.transform, "Splinter", new Vector3(w * 0.5f - 0.2f, h * 0.3f, 0.2f),
                    new Vector3(0.5f, 0.2f, 0.05f), crate, false, Layers.Environment, new Vector3(0f, 0f, 28f));
                for (int k = 0; k < 3; k++)
                    Prim(PrimitiveType.Cube, broken.transform, "Board", new Vector3(R(rng, -w * 0.4f, w * 0.4f), 0.04f + k * 0.03f,
                            R(rng, -1.4f, 1.2f)), new Vector3(R(rng, 0.8f, 1.6f), 0.05f, 0.22f), crate, false, Layers.Environment,
                        new Vector3(0f, R(rng, 0f, 180f), 0f));
                broken.SetActive(false);
                shut.SetActive(false);
                steel.SetActive(false);

                var pt = Point(t, new Vector3(0f, 1.2f, -0.95f));
                var breach = go.AddComponent<Breach>();
                Ser.Edit(breach, so =>
                {
                    so.Str("displayName", spec.name);
                    so.Num("width", w);
                    so.Ref("barrier", bc);
                    so.Ref("obstacle", o);
                    so.Refs("levelVisuals", new Object[] { planks, shut, steel });
                    so.Ref("brokenVisual", broken);
                    so.Ref("point", pt);
                    so.Num("useRange", 2.8f);
                });
                NoStatic(go);
                r.breaches.Add(breach);
            }
        }

        // ------------------------------------------------------------------ the heart: generator room

        static void BuildHeart(Result r, GameConfig config)
        {
            var root = NetRoot("UniversityBuilding", new Vector3(0f, G, 10.4f), Quaternion.identity);
            r.building = root;
            var t = root.transform;
            var fp = new GameObject("Footprint");
            fp.transform.SetParent(t, false);
            fp.transform.localPosition = new Vector3(0f, 1.2f, 0f);
            fp.layer = Layers.Building;
            r.footprint = fp.AddComponent<BoxCollider>();
            r.footprint.size = new Vector3(4.4f, 2.4f, 2.6f);
            Static(fp);

            void P(PrimitiveType type, string n, Vector3 pos, Vector3 size, Material m, Vector3 euler = default) =>
                Prim(type, t, n, pos, size, m, false, Layers.Building, euler);
            P(PrimitiveType.Cube, "Base", new Vector3(0f, 0.15f, 0f), new Vector3(4.6f, 0.3f, 2.8f), steelPlate);
            P(PrimitiveType.Cube, "Body", new Vector3(0f, 1.2f, 0f), new Vector3(3.4f, 1.8f, 2f), genBody);
            P(PrimitiveType.Cylinder, "FlywheelL", new Vector3(-1.95f, 1.2f, 0f), new Vector3(1.5f, 0.18f, 1.5f), steelPlate, new Vector3(0f, 0f, 90f));
            P(PrimitiveType.Cylinder, "FlywheelR", new Vector3(1.95f, 1.2f, 0f), new Vector3(1.5f, 0.18f, 1.5f), steelPlate, new Vector3(0f, 0f, 90f));
            P(PrimitiveType.Cube, "Radiator", new Vector3(0f, 2.3f, 0f), new Vector3(3f, 0.4f, 1.6f), mullion);
            P(PrimitiveType.Cube, "GlowFront", new Vector3(0f, 1.45f, -1.01f), new Vector3(2.8f, 0.22f, 0.03f), genGlow);
            P(PrimitiveType.Cube, "GlowBack", new Vector3(0f, 1.45f, 1.01f), new Vector3(2.8f, 0.22f, 0.03f), genGlow);
            P(PrimitiveType.Cube, "Gauge", new Vector3(-0.9f, 0.85f, -1.02f), new Vector3(0.5f, 0.35f, 0.03f), screenMat);
            P(PrimitiveType.Cylinder, "Exhaust", new Vector3(1.1f, 3f, 0.5f), new Vector3(0.32f, 0.75f, 0.32f), band);
            P(PrimitiveType.Cylinder, "Exhaust", new Vector3(-1.1f, 3f, 0.5f), new Vector3(0.32f, 0.75f, 0.32f), band);
            for (int i = 0; i < 4; i++)
                P(PrimitiveType.Cylinder, "Cable", new Vector3(-1.5f + i, 0.12f, -2.2f), new Vector3(0.12f, 0.9f, 0.12f), carBlack,
                    new Vector3(90f, 0f, 0f));
            var gl = PointLight(t, "GeneratorLight", new Vector3(0f, 2.9f, -1.6f), new Color(0.35f, 0.85f, 1f), 2.4f, 7f);
            Flicker(gl, Util.LightFlicker.Mode.Fire, 0.4f);

            // reinforcement armour (shown per level)
            var armor = new GameObject[CampusBuilding.MaxArmor];
            for (int i = 0; i < armor.Length; i++)
            {
                armor[i] = new GameObject($"Armor{i + 1}");
                armor[i].transform.SetParent(t, false);
            }
            Prim(PrimitiveType.Cube, armor[0].transform, "PlateF", new Vector3(0f, 1.2f, -1.2f), new Vector3(4.2f, 1.9f, 0.1f), steelPlate, false,
                Layers.Building);
            Prim(PrimitiveType.Cube, armor[0].transform, "PlateB", new Vector3(0f, 1.2f, 1.2f), new Vector3(4.2f, 1.9f, 0.1f), steelPlate, false,
                Layers.Building);
            Prim(PrimitiveType.Cube, armor[1].transform, "PlateL", new Vector3(-2.35f, 1.2f, 0f), new Vector3(0.1f, 1.9f, 2.4f), steelPlate, false,
                Layers.Building);
            Prim(PrimitiveType.Cube, armor[1].transform, "PlateR", new Vector3(2.35f, 1.2f, 0f), new Vector3(0.1f, 1.9f, 2.4f), steelPlate, false,
                Layers.Building);
            Prim(PrimitiveType.Cube, armor[2].transform, "Cage", new Vector3(0f, 2.65f, 0f), new Vector3(4.5f, 0.1f, 2.7f), gateMat, false,
                Layers.Building);
            for (int i = 0; i < 4; i++)
                Prim(PrimitiveType.Cube, armor[2].transform, "CagePost",
                    new Vector3(i % 2 == 0 ? -2.2f : 2.2f, 1.35f, i < 2 ? -1.3f : 1.3f), new Vector3(0.1f, 2.6f, 0.1f), gateMat, false,
                    Layers.Building);
            foreach (var a in armor) a.SetActive(false);

            // consoles along the side walls
            Console(r, t, "Console_Repair", new Vector3(-HeartX + 0.65f, G, 8.2f), -90f, HeartConsole.Kind.Repair);
            Console(r, t, "Console_Power", new Vector3(-HeartX + 0.65f, G, 12.4f), -90f, HeartConsole.Kind.Power);
            Console(r, t, "Console_Reinforce", new Vector3(HeartX - 0.65f, G, 8.2f), 90f, HeartConsole.Kind.Reinforce);
            // warning stripes and the room's lights
            B(t, "Stripe", -3.2f, 3.2f, 0.005f, 0.012f, -2.1f, -1.9f, padMat, false, Layers.Building);

            r.smoke = new[]
            {
                DamageSmoke(t, "Smoke_1", new Vector3(-1.2f, 2.6f, 0f), false),
                DamageSmoke(t, "Smoke_2", new Vector3(1.4f, 2.4f, 0.4f), true),
                DamageSmoke(t, "Smoke_3", new Vector3(0f, 3.2f, -0.8f), true),
            };

            var health = root.AddComponent<Health>();
            Ser.Edit(health, so =>
            {
                so.Num("maxHp", config.buildingMaxHp);
                so.Enum("team", (int)Team.Defenders);
            });
            var cb = root.AddComponent<CampusBuilding>();
            Ser.Edit(cb, so =>
            {
                so.Ref("footprint", r.footprint);
                so.Refs("damageSmoke", r.smoke.Cast<Object>().ToList());
                so.Box("interior", new Bounds(new Vector3(0f, 8.6f, 0f), new Vector3(IX * 2f, 17.2f, IZ * 2f)));
                so.Refs("powerLights", PowerLights.Cast<Object>().ToList());
                so.Refs("emergencyLights", EmergencyLights.Cast<Object>().ToList());
                so.Refs("powerGlow", PowerGlow.Cast<Object>().ToList());
                so.Ref("glowOn", panelOn);
                so.Ref("glowOff", panelOff);
                so.Refs("armorParts", armor.Cast<Object>().ToList());
            });
            NoStatic(root);
            GameObjectUtility.SetStaticEditorFlags(fp, StaticEditorFlags.BatchingStatic);
        }

        static void Console(Result r, Transform heart, string name, Vector3 pos, float yaw, HeartConsole.Kind kind)
        {
            var go = new GameObject(name);
            go.transform.SetParent(heart, false);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            var t = go.transform;
            Prim(PrimitiveType.Cube, t, "Desk", new Vector3(0f, 0.55f, 0f), new Vector3(1.1f, 1.1f, 0.6f), genBody, true);
            Prim(PrimitiveType.Cube, t, "Screen", new Vector3(0f, 1.3f, 0.1f), new Vector3(0.9f, 0.55f, 0.06f),
                kind == HeartConsole.Kind.Power ? genGlow : screenMat, false, Layers.Environment, new Vector3(-12f, 0f, 0f));
            Prim(PrimitiveType.Cube, t, "Keys", new Vector3(0f, 1.12f, -0.18f), new Vector3(0.8f, 0.04f, 0.25f), mullion, false);
            var pt = Point(t, new Vector3(0f, 1.1f, -0.7f));
            var hc = go.AddComponent<HeartConsole>();
            Ser.Edit(hc, so =>
            {
                so.Enum("kind", (int)kind);
                so.Ref("point", pt);
                so.Num("useRange", 2.4f);
            });
            r.consoles.Add(hc);
        }

        // ------------------------------------------------------------------ the festive tree

        static void BuildFestiveTree(Result r, GameObject giftPrefab)
        {
            var root = NetRoot("FestiveTree", TreePos, Quaternion.identity);
            var t = root.transform;
            const float scale = 1.4f;
            var model = NatureAssets.Place("XmasTree", t, Vector3.zero, 0f, scale, false);
            model.name = "XmasTreeModel";
            foreach (var mr in model.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                bool fx = mr.sharedMaterials.Any(m => m != null && (m.shader.name == "Hallow/Snowfall" || m.shader.name == "Hallow/Twinkle"));
                if (fx) mr.shadowCastingMode = ShadowCastingMode.Off;
                foreach (var m in mr.sharedMaterials)
                {
                    if (m == null || m.shader.name != "Hallow/Snowfall") continue;
                    var b = mf.sharedMesh.bounds;
                    m.SetFloat("_MinY", b.min.y);
                    m.SetFloat("_MaxY", b.max.y);
                    EditorUtility.SetDirty(m);
                    Debug.Log($"[Campus] snow range {b.min.y:0.###}..{b.max.y:0.###} ({mr.name})");
                }
            }
            var bounds = new Bounds(TreePos, Vector3.zero);
            foreach (var rd in model.GetComponentsInChildren<Renderer>(true)) bounds.Encapsulate(rd.bounds);
            Debug.Log($"[Campus] festive tree bounds {bounds.min} .. {bounds.max}");

            var col = new GameObject("TreeCollider");
            col.transform.SetParent(t, false);
            col.layer = Layers.Environment;
            var cap = col.AddComponent<CapsuleCollider>();
            cap.radius = 2.4f;
            cap.height = 9f;
            cap.center = new Vector3(0f, 4.5f, 0f);

            // coloured lights around it (they flash when it drops presents) and a warm light from the skylight
            var colors = new[] { new Color(1f, 0.25f, 0.2f), new Color(1f, 0.75f, 0.3f), new Color(0.3f, 0.55f, 1f), new Color(0.35f, 1f, 0.45f) };
            var lights = new List<Light>();
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI * 0.5f + 0.4f;
                lights.Add(PointLight(t, "TreeLight", new Vector3(Mathf.Cos(a) * 3.6f, 2.2f + i * 1.9f, Mathf.Sin(a) * 3.6f), colors[i], 2.2f,
                    9f));
            }
            lights.Add(PointLight(t, "StarLight", new Vector3(0f, 9.4f * scale * 0.97f, 0f), new Color(1f, 0.8f, 0.4f), 3f, 12f));

            // the burst of sparks when presents drop
            var bgo = new GameObject("GiftBurst");
            bgo.transform.SetParent(t, false);
            bgo.transform.localPosition = new Vector3(0f, 9f, 0f);
            var ps = bgo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.duration = 1.5f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 9f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.22f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.85f, 0.4f), new Color(1f, 0.3f, 0.25f));
            main.gravityModifier = 0.6f;
            main.maxParticles = 300;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 160), new ParticleSystem.Burst(0.5f, 80) });
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = 0.8f;
            var cl = ps.colorOverLifetime;
            cl.enabled = true;
            cl.color = Grad(new[] { (Color.white, 0f), (Color.white, 1f) }, new[] { (1f, 0f), (1f, 0.6f), (0f, 1f) });
            var pr = bgo.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = ember;
            pr.shadowCastingMode = ShadowCastingMode.Off;

            // where the presents land: a ring around the tree's foot
            var drops = new List<Object>();
            for (int i = 0; i < 10; i++)
            {
                float a = (18f + i * 36f) * Mathf.Deg2Rad;
                var d = new GameObject($"Drop_{i}");
                d.transform.SetParent(t, false);
                d.transform.localPosition = new Vector3(Mathf.Sin(a) * 7.4f, 0.02f, Mathf.Cos(a) * 7.2f);
                d.transform.localRotation = Quaternion.Euler(0f, i * 36f, 0f);
                drops.Add(d.transform);
            }

            var gt = root.AddComponent<GiftTree>();
            Ser.Edit(gt, so =>
            {
                so.Ref("giftPrefab", giftPrefab);
                so.Refs("dropPoints", drops);
                so.Ref("burst", ps);
                so.Refs("flashLights", lights.Cast<Object>().ToList());
            });
            NoStatic(root);
            r.giftTree = gt;
        }
    }
}
