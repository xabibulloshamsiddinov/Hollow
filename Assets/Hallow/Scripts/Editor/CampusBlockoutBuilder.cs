using System.Collections.Generic;
using Hallow.Building;
using Hallow.Core;
using Hallow.Util;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hallow.EditorTools
{
    /// <summary>The campus at dusk during the outbreak: the Millat Umidi University building in the middle
    /// (<c>CampusUniversity.cs</c>, enterable, after the user's reference elevations), a fenced yard with three
    /// gates (north, east, west), paths, the user's trees (Asset/Nature), street lamps, a car park, burning
    /// barrels and wrecks, sandbags, blood and ground mist. Textures are generated (<see cref="ProceduralTextures"/>).</summary>
    public static partial class CampusBlockoutBuilder
    {
        public const float Fence = 55f;       // half size of the fenced yard
        public const float GateHalf = 4.5f;   // half width of a gate opening
        public const float BuildingW = 48.3f, BuildingD = 28.3f, FloorH = 4f; // outer faces of the university
        public const int Floors = 4;

        public class Result
        {
            public GameObject environment;
            public GameObject building;        // the heart (generator room): NetworkObject + Health + CampusBuilding
            public BoxCollider footprint;
            public GameObject[] smoke;
            public Transform[] zombieSpawns;
            public Transform[] playerSpawns;
            public readonly List<Breach> breaches = new();
            public readonly List<RoomLock> locks = new();
            public readonly List<TurretMount> mounts = new();
            public readonly List<HeartConsole> consoles = new();
            public readonly List<ArmoryRack> racks = new();
            public MedBay medBay;
            public GiftTree giftTree;
        }

        static Material grass, path, asphalt, concrete, wall, wallDark, glass, glassLit, glassCool, roof, metal, brick, trunk,
            leaves, leavesDark, leavesAutumn, pine, pole, lampOn, lampOff, paint, carRed, carBlue, carWhite, carBlack, carBurnt,
            tire, wood, crate, barrel, sandbag, sign, blood, tuft, beam, flame, smoke, ember, mist, policeRed, policeBlue,
            policeOff, soil, headlight;

        static readonly List<Rect> Paved = new();

        static void Mats()
        {
            ProceduralTextures.Generate();
            grass = EditorMaterials.LitTex("Grass", ProceduralTextures.Grass, ProceduralTextures.GrassN, 3.5f,
                new Color(1.75f, 1.65f, 1.4f), 0.08f);
            EditorMaterials.AddMacroVariation(grass, ProceduralTextures.Macro, 45f);
            path = EditorMaterials.LitTex("Path", ProceduralTextures.Paving, ProceduralTextures.PavingN, 2f, new Color(1.25f, 1.22f, 1.18f), 0.22f);
            asphalt = EditorMaterials.LitTex("Asphalt", ProceduralTextures.Asphalt, ProceduralTextures.AsphaltN, 4f, new Color(1.35f, 1.35f, 1.35f), 0.32f);
            concrete = EditorMaterials.LitTex("Concrete", ProceduralTextures.Concrete, ProceduralTextures.ConcreteN, 3f, Color.white, 0.15f);
            wall = EditorMaterials.LitTex("BuildingWall", ProceduralTextures.Plaster, ProceduralTextures.PlasterN, 3f,
                new Color(1.06f, 1.03f, 1f), 0.12f);
            wallDark = EditorMaterials.LitTex("BuildingTrim", ProceduralTextures.Concrete, ProceduralTextures.ConcreteN, 2.5f,
                new Color(0.72f, 0.7f, 0.7f), 0.18f);
            glass = EditorMaterials.Lit("WindowGlass", new Color(0.04f, 0.055f, 0.07f), 0.95f, 0.4f);
            glassLit = EditorMaterials.Lit("WindowLit", new Color(0.85f, 0.7f, 0.45f), 0.7f, 0f, new Color(1.5f, 0.92f, 0.42f));
            glassCool = EditorMaterials.Lit("WindowLitCool", new Color(0.6f, 0.75f, 0.85f), 0.7f, 0f, new Color(0.45f, 0.72f, 0.95f));
            roof = EditorMaterials.LitTex("Roof", ProceduralTextures.Concrete, ProceduralTextures.ConcreteN, 4f,
                new Color(0.55f, 0.55f, 0.58f), 0.1f);
            metal = EditorMaterials.LitTex("FenceMetal", ProceduralTextures.Metal, ProceduralTextures.MetalN, 2f, new Color(1.3f, 1.3f, 1.3f), 0.26f, 0.35f);
            brick = EditorMaterials.LitTex("Brick", ProceduralTextures.Brick, ProceduralTextures.BrickN, 1.2f, Color.white, 0.1f);
            trunk = EditorMaterials.LitTex("TreeTrunk", ProceduralTextures.Bark, ProceduralTextures.BarkN, 1f, new Color(1.7f, 1.6f, 1.5f), 0.05f);
            leaves = EditorMaterials.LitTex("TreeLeaves", ProceduralTextures.Leaves, ProceduralTextures.LeavesN, 0.34f,
                new Color(2.3f, 2.3f, 2f), 0.06f);
            leavesDark = EditorMaterials.LitTex("TreeLeavesDark", ProceduralTextures.Leaves, ProceduralTextures.LeavesN, 0.3f,
                new Color(1.5f, 1.75f, 1.6f), 0.06f);
            leavesAutumn = EditorMaterials.LitTex("TreeLeavesAutumn", ProceduralTextures.Leaves, ProceduralTextures.LeavesN, 0.3f,
                new Color(3.6f, 1.7f, 0.65f), 0.06f);
            pine = EditorMaterials.LitTex("PineNeedles", ProceduralTextures.Leaves, ProceduralTextures.LeavesN, 1.2f,
                new Color(1.15f, 1.5f, 1.35f), 0.05f);
            pole = EditorMaterials.LitTex("LampPole", ProceduralTextures.Metal, ProceduralTextures.MetalN, 1f, new Color(1.2f, 1.2f, 1.25f), 0.45f, 0.6f);
            lampOn = EditorMaterials.Lit("LampHead", new Color(1f, 0.85f, 0.6f), 0.5f, 0f, new Color(3.2f, 1.8f, 0.7f));
            lampOff = EditorMaterials.Lit("LampHeadOff", new Color(0.12f, 0.11f, 0.1f), 0.7f);
            paint = EditorMaterials.Lit("PaintWhite", new Color(0.62f, 0.6f, 0.55f), 0.25f);
            carRed = EditorMaterials.Lit("CarRed", new Color(0.45f, 0.06f, 0.05f), 0.75f, 0.35f);
            carBlue = EditorMaterials.Lit("CarBlue", new Color(0.08f, 0.15f, 0.34f), 0.75f, 0.35f);
            carWhite = EditorMaterials.Lit("CarWhite", new Color(0.75f, 0.75f, 0.74f), 0.75f, 0.3f);
            carBlack = EditorMaterials.Lit("CarBlack", new Color(0.04f, 0.04f, 0.045f), 0.8f, 0.4f);
            carBurnt = EditorMaterials.LitTex("CarBurnt", ProceduralTextures.Metal, ProceduralTextures.MetalN, 1.5f,
                new Color(0.55f, 0.45f, 0.4f), 0.15f, 0.3f);
            tire = EditorMaterials.Lit("Tire", new Color(0.035f, 0.035f, 0.035f), 0.15f);
            wood = EditorMaterials.LitTex("BenchWood", ProceduralTextures.Bark, ProceduralTextures.BarkN, 0.6f, new Color(2.2f, 1.7f, 1.3f), 0.12f);
            crate = EditorMaterials.LitTex("CrateWood", ProceduralTextures.Bark, ProceduralTextures.BarkN, 0.7f, new Color(2.3f, 1.9f, 1.4f), 0.1f);
            barrel = EditorMaterials.LitTex("OilBarrel", ProceduralTextures.Metal, ProceduralTextures.MetalN, 0.5f,
                new Color(2.4f, 1.25f, 0.8f), 0.3f, 0.45f);
            sandbag = EditorMaterials.LitTex("Sandbags", ProceduralTextures.Concrete, ProceduralTextures.ConcreteN, 0.8f,
                new Color(1.35f, 1.12f, 0.78f), 0.05f);
            soil = EditorMaterials.LitTex("Soil", ProceduralTextures.Concrete, ProceduralTextures.ConcreteN, 1.5f,
                new Color(0.55f, 0.4f, 0.3f), 0.05f);
            sign = EditorMaterials.Lit("SignBoard", new Color(0.05f, 0.1f, 0.25f), 0.5f, 0f, new Color(0.04f, 0.1f, 0.3f));
            headlight = EditorMaterials.Lit("CarHeadlight", new Color(0.9f, 0.9f, 0.8f), 0.8f, 0f, new Color(1.2f, 1.15f, 0.9f));
            blood = EditorMaterials.Decal("BloodDecal", ProceduralTextures.Blood, new Color(0.8f, 0.75f, 0.75f), 0.3f);
            tuft = EditorMaterials.LitCutout("GrassTuft", ProceduralTextures.Tuft, new Color(1.05f, 1.05f, 1f));
            beam = EditorMaterials.Particle("FxLampBeam", new Color(1f, 0.62f, 0.32f, 0.11f), ProceduralTextures.Beam, true);
            beam.SetFloat("_Cull", 0f);
            beam.SetTextureScale("_BaseMap", new Vector2(1f, 1f / LampBeamSlant));
            flame = EditorMaterials.Particle("FxFlame", new Color(1f, 0.62f, 0.3f, 1f), ProceduralTextures.Soft, true);
            smoke = EditorMaterials.Particle("FxSmoke", new Color(0.07f, 0.065f, 0.065f, 0.55f), ProceduralTextures.Soft);
            ember = EditorMaterials.Particle("FxEmber", new Color(1f, 0.55f, 0.2f, 1f), ProceduralTextures.Soft, true);
            mist = EditorMaterials.Particle("FxMist", new Color(0.6f, 0.58f, 0.65f, 0.11f), ProceduralTextures.Soft);
            policeRed = EditorMaterials.Lit("PoliceRed", new Color(0.8f, 0.05f, 0.05f), 0.7f, 0f, new Color(8f, 0.2f, 0.15f));
            policeBlue = EditorMaterials.Lit("PoliceBlue", new Color(0.05f, 0.1f, 0.8f), 0.7f, 0f, new Color(0.2f, 0.6f, 9f));
            policeOff = EditorMaterials.Lit("PoliceLightOff", new Color(0.15f, 0.15f, 0.17f), 0.8f);
        }

        // ------------------------------------------------------------------ primitives

        static void Static(GameObject go) =>
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);

        static GameObject Prim(PrimitiveType type, Transform parent, string name, Vector3 pos, Vector3 scale, Material mat,
            bool collider, int layer = Layers.Environment, float yaw = 0f) =>
            Prim(type, parent, name, pos, scale, mat, collider, layer, new Vector3(0f, yaw, 0f));

        static GameObject Prim(PrimitiveType type, Transform parent, string name, Vector3 pos, Vector3 scale, Material mat,
            bool collider, int layer, Vector3 euler)
        {
            GameObject go;
            if (type == PrimitiveType.Cube)
            {
                // box with UVs in metres (see BlockoutMeshes), real size instead of a scaled unit cube
                go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
                go.GetComponent<MeshFilter>().sharedMesh = BlockoutMeshes.Box(scale);
                if (collider) go.AddComponent<BoxCollider>().size = scale;
            }
            else
            {
                go = GameObject.CreatePrimitive(type);
                go.name = name;
                if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
            }
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            if (type != PrimitiveType.Cube) go.transform.localScale = scale;
            go.layer = layer;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            Static(go);
            return go;
        }

        static GameObject Cube(Transform p, string n, Vector3 pos, Vector3 s, Material m, bool col = true, float yaw = 0f) =>
            Prim(PrimitiveType.Cube, p, n, pos, s, m, col, Layers.Environment, yaw);

        static GameObject MeshObj(Transform parent, string name, Mesh mesh, Vector3 pos, Quaternion rot, Material mat,
            bool shadows = true, int layer = Layers.Environment)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.layer = layer;
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            if (!shadows) mr.shadowCastingMode = ShadowCastingMode.Off;
            Static(go);
            return go;
        }

        static Transform Group(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            return go.transform;
        }

        static Light PointLight(Transform parent, string name, Vector3 pos, Color color, float intensity, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
            return l;
        }

        static void Flicker(Light l, LightFlicker.Mode mode, float speed = 1f, float phase = 0f, Renderer glow = null,
            Material on = null, Material off = null, Renderer extra = null)
        {
            var f = l.gameObject.AddComponent<LightFlicker>();
            Ser.Edit(f, so =>
            {
                so.Enum("mode", (int)mode);
                so.Num("speed", speed);
                so.Num("phase", phase);
                so.Ref("glow", glow);
                so.Ref("glowOn", on);
                so.Ref("glowOff", off);
                so.Ref("extra", extra);
            });
            // these change at runtime, so they must stay out of static batches
            if (glow != null) GameObjectUtility.SetStaticEditorFlags(glow.gameObject, 0);
            if (extra != null) GameObjectUtility.SetStaticEditorFlags(extra.gameObject, 0);
        }

        // ------------------------------------------------------------------ build

        public static Result Build(GameConfig config, GameObject giftPrefab)
        {
            BlockoutMeshes.Begin();
            Mats();
            Paved.Clear();
            var r = new Result();
            var env = new GameObject("Environment");
            r.environment = env;
            var t = env.transform;

            // ground: big slab, top surface at y = 0
            Cube(t, "Ground", new Vector3(0f, -0.25f, 0f), new Vector3(240f, 0.5f, 240f), grass);
            BuildPaths(Group(t, "Paths"));
            BuildFence(Group(t, "Fence"));
            BuildTrees(Group(t, "Trees"));
            BuildLamps(Group(t, "Lamps"));
            BuildCarPark(Group(t, "CarPark"));
            BuildBenches(Group(t, "Benches"));
            BuildUniversity(r, config, giftPrefab);
            BuildOutbreak(Group(t, "Outbreak"));
            BuildGrass(Group(t, "GrassTufts"));

            // zombie spawn points just outside the three gates
            var spawns = Group(t, "ZombieSpawns");
            r.zombieSpawns = new[]
            {
                Marker(spawns, "Spawn_North", new Vector3(0f, 0f, Fence + 14f), 180f),
                Marker(spawns, "Spawn_East", new Vector3(Fence + 14f, 0f, 0f), 270f),
                Marker(spawns, "Spawn_West", new Vector3(-Fence - 14f, 0f, 0f), 90f),
            };
            // the players start inside the lobby, clear of the festive tree and its gift pile
            var ps = Group(t, "PlayerSpawns");
            r.playerSpawns = new[]
            {
                Marker(ps, "PlayerSpawn_1", new Vector3(-11.2f, 0.2f, -12.6f), 0f),
                Marker(ps, "PlayerSpawn_2", new Vector3(11.2f, 0.2f, -12.6f), 0f),
            };
            BlockoutMeshes.End();
            return r;
        }

        static Transform Marker(Transform parent, string name, Vector3 pos, float yaw)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return go.transform;
        }

        static void Pave(Transform t, string name, Vector3 pos, Vector3 size, Material m)
        {
            Cube(t, name, pos, size, m, false);
            Paved.Add(new Rect(pos.x - size.x * 0.5f, pos.z - size.z * 0.5f, size.x, size.z));
        }

        static bool OnPavement(float x, float z, float margin)
        {
            foreach (var p in Paved)
                if (x > p.xMin - margin && x < p.xMax + margin && z > p.yMin - margin && z < p.yMax + margin)
                    return true;
            return false;
        }

        static void BuildPaths(Transform t)
        {
            const float y = 0.01f, h = 0.02f;
            float frontZ = -BuildingD * 0.5f;
            // plaza in front of the main entrance
            Pave(t, "Plaza", new Vector3(0f, y, frontZ - 9f), new Vector3(26f, h, 16f), path);
            // ring path around the building
            Pave(t, "Ring_S", new Vector3(0f, y, frontZ - 2f), new Vector3(BuildingW + 8f, h, 4f), path);
            Pave(t, "Ring_N", new Vector3(0f, y, -frontZ + 2f), new Vector3(BuildingW + 8f, h, 4f), path);
            Pave(t, "Ring_E", new Vector3(BuildingW * 0.5f + 2f, y, 0f), new Vector3(4f, h, BuildingD + 8f), path);
            Pave(t, "Ring_W", new Vector3(-BuildingW * 0.5f - 2f, y, 0f), new Vector3(4f, h, BuildingD + 8f), path);
            // gate roads (asphalt, wider) from each gate to the ring, running on outside the fence
            float nLen = Fence + 40f - (BuildingD * 0.5f + 4f);
            Pave(t, "Road_N", new Vector3(0f, y * 0.5f, BuildingD * 0.5f + 4f + nLen * 0.5f), new Vector3(7f, h, nLen), asphalt);
            float eLen = Fence + 40f - (BuildingW * 0.5f + 4f);
            Pave(t, "Road_E", new Vector3(BuildingW * 0.5f + 4f + eLen * 0.5f, y * 0.5f, 0f), new Vector3(eLen, h, 7f), asphalt);
            Pave(t, "Road_W", new Vector3(-BuildingW * 0.5f - 4f - eLen * 0.5f, y * 0.5f, 0f), new Vector3(eLen, h, 7f), asphalt);
            // south walkway from the plaza to the car park
            Pave(t, "Walk_S", new Vector3(0f, y, frontZ - 30f), new Vector3(4f, h, 26f), path);
            // lane markings on the roads (worn, some missing)
            var rng = new System.Random(3);
            for (float d = BuildingD * 0.5f + 8f; d < Fence + 36f; d += 6f)
                if (rng.NextDouble() > 0.15)
                    Cube(t, "Mark_N", new Vector3(0f, 0.025f, d), new Vector3(0.22f, 0.01f, 2.5f), paint, false);
            for (float d = BuildingW * 0.5f + 8f; d < Fence + 36f; d += 6f)
            {
                if (rng.NextDouble() > 0.15) Cube(t, "Mark_E", new Vector3(d, 0.025f, 0f), new Vector3(2.5f, 0.01f, 0.22f), paint, false);
                if (rng.NextDouble() > 0.15) Cube(t, "Mark_W", new Vector3(-d, 0.025f, 0f), new Vector3(2.5f, 0.01f, 0.22f), paint, false);
            }
        }

        /// <summary>Brick base wall with iron bars above it; one collider per run, bars merged into one mesh.</summary>
        static void BuildFence(Transform t)
        {
            const float h = 2.4f, baseH = 0.7f;
            void Side(string name, bool alongX, float fixedCoord, bool gate)
            {
                var runs = new List<Vector2>();
                if (gate)
                {
                    runs.Add(new Vector2(-Fence, -GateHalf));
                    runs.Add(new Vector2(GateHalf, Fence));
                }
                else runs.Add(new Vector2(-Fence, Fence));
                foreach (var run in runs)
                {
                    float len = run.y - run.x, mid = (run.x + run.y) * 0.5f;
                    Vector3 P(float along, float up) => alongX ? new Vector3(along, up, fixedCoord) : new Vector3(fixedCoord, up, along);
                    Vector3 S(float along, float up, float across) => alongX ? new Vector3(along, up, across) : new Vector3(across, up, along);

                    // invisible blocker for players, zombies and the navmesh
                    var block = new GameObject(name + "_Blocker");
                    block.transform.SetParent(t, false);
                    block.transform.localPosition = P(mid, h * 0.5f);
                    block.layer = Layers.Environment;
                    block.AddComponent<BoxCollider>().size = S(len, h, 0.35f);
                    Static(block);

                    Cube(t, name + "_Base", P(mid, baseH * 0.5f), S(len, baseH, 0.34f), brick, false);
                    Cube(t, name + "_BaseCap", P(mid, baseH + 0.04f), S(len, 0.08f, 0.4f), concrete, false);
                    Cube(t, name + "_RailTop", P(mid, h - 0.06f), S(len, 0.06f, 0.06f), metal, false);
                    Cube(t, name + "_RailMid", P(mid, baseH + 0.25f), S(len, 0.05f, 0.05f), metal, false);

                    var combine = new List<CombineInstance>();
                    var bar = BlockoutMeshes.Box(new Vector3(0.035f, h - baseH - 0.05f, 0.035f));
                    for (float s = run.x + 0.2f; s < run.y - 0.1f; s += 0.24f)
                    {
                        var local = P(s, baseH + (h - baseH) * 0.5f) - P(mid, 0f);
                        combine.Add(new CombineInstance { mesh = bar, transform = Matrix4x4.Translate(local) });
                    }
                    var bars = new Mesh { name = name + "_Bars", indexFormat = IndexFormat.UInt32 };
                    bars.CombineMeshes(combine.ToArray(), true, true);
                    BlockoutMeshes.Add(bars);
                    MeshObj(t, name + "_Bars", bars, P(mid, 0f), Quaternion.identity, metal);

                    for (float s = run.x; s <= run.y + 0.01f; s += 5f)
                    {
                        Cube(t, name + "_Post", P(s, h * 0.55f), S(0.42f, h * 1.1f, 0.42f), brick, false);
                        Cube(t, name + "_PostCap", P(s, h * 1.1f + 0.05f), S(0.5f, 0.1f, 0.5f), concrete, false);
                    }
                }
                if (gate)
                {
                    for (int i = -1; i <= 1; i += 2)
                    {
                        float c = i * (GateHalf + 0.6f);
                        Vector3 gp = alongX ? new Vector3(c, 1.8f, fixedCoord) : new Vector3(fixedCoord, 1.8f, c);
                        Cube(t, name + "_GatePillar", gp, new Vector3(1.2f, 3.6f, 1.2f), brick);
                        Cube(t, name + "_GateCap", gp + Vector3.up * 1.9f, new Vector3(1.4f, 0.2f, 1.4f), concrete, false);
                    }
                    // the gate itself: one wing torn off and lying on the ground, the other hanging open
                    float sgn = fixedCoord > 0 ? 1f : -1f;
                    var open = alongX
                        ? new Vector3(-GateHalf + 0.2f, 1.2f, fixedCoord + sgn * 2.1f)
                        : new Vector3(fixedCoord + sgn * 2.1f, 1.2f, -GateHalf + 0.2f);
                    Cube(t, name + "_GateWing", open, alongX ? new Vector3(0.08f, 2f, 4f) : new Vector3(4f, 2f, 0.08f), metal, false,
                        alongX ? 12f : -12f);
                    var fallen = alongX
                        ? new Vector3(GateHalf + 2.5f, 0.06f, fixedCoord + sgn * 3.5f)
                        : new Vector3(fixedCoord + sgn * 3.5f, 0.06f, GateHalf + 2.5f);
                    Prim(PrimitiveType.Cube, t, name + "_GateFallen", fallen, new Vector3(4f, 0.08f, 2f), metal, false, Layers.Environment,
                        new Vector3(0f, alongX ? 25f : 65f, 0f));
                }
            }
            Side("Fence_N", true, Fence, true);
            Side("Fence_S", true, -Fence, false);
            Side("Fence_E", false, Fence, true);
            Side("Fence_W", false, -Fence, true);
        }

        // ------------------------------------------------------------------ trees

        /// <summary>The user's trees (Asset/Nature, see <see cref="NatureAssets"/>): the pine and three broadleaf
        /// trees. The ones near the building sway in the wind (their own morph animation); the rest, and the
        /// tree line outside the fence, are static meshes.</summary>
        static void BuildTrees(Transform t)
        {
            var rng = new System.Random(2026);
            string[] broad = { "TreeA", "TreeB", "TreeC" };
            int placed = 0, tries = 0, swaying = 0;
            while (placed < 50 && tries++ < 3000)
            {
                float x = (float)(rng.NextDouble() * 2 - 1) * (Fence - 4f);
                float z = (float)(rng.NextDouble() * 2 - 1) * (Fence - 4f);
                if (Mathf.Abs(x) < BuildingW * 0.5f + 9f && Mathf.Abs(z) < BuildingD * 0.5f + 9f) continue; // building + ring
                if (Mathf.Abs(x) < 7f && z > 0f) continue;                       // north road
                if (Mathf.Abs(z) < 7f && Mathf.Abs(x) > BuildingW * 0.5f) continue; // east / west roads
                if (Mathf.Abs(x) < 16f && z < 0f && z > -BuildingD * 0.5f - 22f) continue; // plaza + spawns
                if (x < -20f && z < -32f) continue;                              // car park
                if (Mathf.Abs(x) < 5f && z < 0f) continue;                       // south walk
                bool isPine = rng.NextDouble() < 0.35;
                float s = R(rng, 0.8f, 1.2f);
                bool near = Mathf.Abs(x) < BuildingW * 0.5f + 24f && Mathf.Abs(z) < BuildingD * 0.5f + 24f;
                bool sway = !isPine && near && swaying < 18;
                if (sway) swaying++;
                var tree = NatureAssets.Place(isPine ? "Pine" : broad[rng.Next(broad.Length)], t, new Vector3(x, 0f, z), R(rng, 0f, 360f), s, sway);
                TrunkCollider(tree.transform, isPine ? 0.3f : 0.35f, 3f);
                placed++;
            }
            // a dark tree line outside the fence so the horizon is not empty
            for (int i = 0; i < 90; i++)
            {
                float a = (float)(rng.NextDouble() * Mathf.PI * 2);
                float d = Fence + 8f + (float)rng.NextDouble() * 45f;
                var p = new Vector3(Mathf.Cos(a) * d, 0f, Mathf.Sin(a) * d);
                if (Mathf.Abs(p.x) < 10f || Mathf.Abs(p.z) < 10f) continue; // keep the approach roads clear
                bool isPine = rng.NextDouble() < 0.5;
                var tree = NatureAssets.Place(isPine ? "Pine" : broad[rng.Next(broad.Length)], t, p, R(rng, 0f, 360f),
                    R(rng, 0.85f, 1.35f) * (isPine ? 1.15f : 1f), false);
                TrunkCollider(tree.transform, 0.35f, 3f);
            }
        }

        static float R(System.Random rng, float a, float b) => a + (float)rng.NextDouble() * (b - a);

        static void TrunkCollider(Transform root, float radius, float height)
        {
            var cap = root.gameObject.AddComponent<CapsuleCollider>();
            cap.radius = radius;
            cap.height = height;
            cap.center = new Vector3(0f, height * 0.5f, 0f);
            root.gameObject.layer = Layers.Environment;
        }

        // ------------------------------------------------------------------ grass

        /// <summary>Thousands of crossed-quad grass tufts merged into a few meshes (one draw each).</summary>
        static void BuildGrass(Transform t)
        {
            var rng = new System.Random(77);
            const int chunks = 4;
            var verts = new List<Vector3>[chunks];
            var uvs = new List<Vector2>[chunks];
            var tris = new List<int>[chunks];
            for (int i = 0; i < chunks; i++)
            {
                verts[i] = new List<Vector3>();
                uvs[i] = new List<Vector2>();
                tris[i] = new List<int>();
            }
            int placed = 0;
            for (int tries = 0; placed < 4200 && tries < 40000; tries++)
            {
                float x = R(rng, -Fence - 20f, Fence + 20f), z = R(rng, -Fence - 20f, Fence + 20f);
                if (Mathf.Abs(Mathf.Abs(x) - Fence) < 0.6f && Mathf.Abs(z) < Fence + 0.6f) continue;
                if (Mathf.Abs(Mathf.Abs(z) - Fence) < 0.6f && Mathf.Abs(x) < Fence + 0.6f) continue;
                if (Mathf.Abs(x) < BuildingW * 0.5f + 1.5f && Mathf.Abs(z) < BuildingD * 0.5f + 1.5f) continue;
                if (OnPavement(x, z, 0.25f)) continue;
                if (x < -21f && x > -55f && z < -34f && z > -54f) continue; // car park lot
                int c = (x < 0 ? 0 : 1) + (z < 0 ? 0 : 2);
                float w = R(rng, 0.45f, 0.85f), hgt = R(rng, 0.3f, 0.6f), yaw = R(rng, 0f, 180f);
                for (int q = 0; q < 2; q++)
                {
                    var rot = Quaternion.Euler(0f, yaw + q * 90f, 0f);
                    int b = verts[c].Count;
                    var basePos = new Vector3(x, 0f, z);
                    verts[c].Add(basePos + rot * new Vector3(-w * 0.5f, 0f, 0f));
                    verts[c].Add(basePos + rot * new Vector3(w * 0.5f, 0f, 0f));
                    verts[c].Add(basePos + rot * new Vector3(w * 0.5f, hgt, 0f));
                    verts[c].Add(basePos + rot * new Vector3(-w * 0.5f, hgt, 0f));
                    uvs[c].Add(new Vector2(0f, 0f));
                    uvs[c].Add(new Vector2(1f, 0f));
                    uvs[c].Add(new Vector2(1f, 1f));
                    uvs[c].Add(new Vector2(0f, 1f));
                    tris[c].AddRange(new[] { b, b + 2, b + 1, b, b + 3, b + 2 });
                }
                placed++;
            }
            for (int i = 0; i < chunks; i++)
            {
                var m = new Mesh { name = "GrassChunk" + i, indexFormat = IndexFormat.UInt32 };
                m.SetVertices(verts[i]);
                m.SetUVs(0, uvs[i]);
                m.SetTriangles(tris[i], 0);
                // normals point up so the tufts shade like the ground they stand on
                var n = new Vector3[verts[i].Count];
                for (int k = 0; k < n.Length; k++) n[k] = Vector3.up;
                m.normals = n;
                m.RecalculateTangents();
                m.RecalculateBounds();
                BlockoutMeshes.Add(m);
                MeshObj(t, "Grass" + i, m, Vector3.zero, Quaternion.identity, tuft, false);
            }
        }

        // ------------------------------------------------------------------ lamps

        const float LampBeamRadius = 2.6f, LampBeamHeight = 4.4f;
        static readonly float LampBeamSlant = Mathf.Sqrt(LampBeamRadius * LampBeamRadius + LampBeamHeight * LampBeamHeight);

        static void BuildLamps(Transform t)
        {
            var spots = new List<Vector3>();
            float frontZ = -BuildingD * 0.5f;
            for (float x = -BuildingW * 0.5f; x <= BuildingW * 0.5f + 0.1f; x += 10f)
            {
                spots.Add(new Vector3(x, 0f, frontZ - 4.6f));
                spots.Add(new Vector3(x, 0f, -frontZ + 4.6f));
            }
            for (float d = BuildingD * 0.5f + 14f; d < Fence; d += 13f) spots.Add(new Vector3(4.5f, 0f, d));
            for (float d = BuildingW * 0.5f + 12f; d < Fence; d += 13f)
            {
                spots.Add(new Vector3(d, 0f, 4.5f));
                spots.Add(new Vector3(-d, 0f, -4.5f));
            }
            spots.Add(new Vector3(-26f, 0f, -36f)); // car park
            spots.Add(new Vector3(-48f, 0f, -36f));

            var beamMesh = BlockoutMeshes.Cone(LampBeamRadius, LampBeamHeight, 16);
            int i = 0;
            foreach (var p in spots)
            {
                int kind = i++ % 7; // 0: dead, 3: flickering, others: steady
                var root = Group(t, "Lamp");
                root.localPosition = p;
                Prim(PrimitiveType.Cylinder, root, "Pole", new Vector3(0f, 2.4f, 0f), new Vector3(0.14f, 2.4f, 0.14f), pole, true);
                Prim(PrimitiveType.Cylinder, root, "Foot", new Vector3(0f, 0.2f, 0f), new Vector3(0.3f, 0.2f, 0.3f), pole, false);
                Cube(root, "Hood", new Vector3(0f, 4.9f, 0f), new Vector3(0.7f, 0.12f, 0.7f), pole, false);
                var head = Cube(root, "Head", new Vector3(0f, 4.78f, 0f), new Vector3(0.5f, 0.14f, 0.5f), kind == 0 ? lampOff : lampOn, false);
                if (kind == 0) continue;

                var l = PointLight(root, "Light", new Vector3(0f, 4.4f, 0f), new Color(1f, 0.6f, 0.3f), 5.5f, 15f);
                var b = MeshObj(root, "Beam", beamMesh, Vector3.zero, Quaternion.identity, beam, false);
                if (kind == 3)
                    Flicker(l, LightFlicker.Mode.Broken, 1f, 0f, head.GetComponent<MeshRenderer>(), lampOn, lampOff,
                        b.GetComponent<MeshRenderer>());
            }
        }

        // ------------------------------------------------------------------ car park, benches

        static void BuildCarPark(Transform t)
        {
            var origin = new Vector3(-38f, 0f, -44f);
            Pave(t, "Lot", origin + new Vector3(0f, 0.012f, 0f), new Vector3(30f, 0.02f, 16f), asphalt);
            var mats = new[] { carRed, carBlue, carBurnt, carBlack, carWhite, carBlue, carRed, carBlack };
            for (int i = 0; i < 8; i++)
            {
                float x = -12f + (i % 4) * 7.5f;
                float z = i < 4 ? -4f : 4f;
                Cube(t, "Line", origin + new Vector3(x + 3.75f, 0.025f, z), new Vector3(0.15f, 0.01f, 5f), paint, false);
                if (i == 5) continue; // one empty space
                float skew = i == 2 ? 14f : (i * 37 % 7) - 3f;
                Car(t, origin + new Vector3(x + 0.5f, 0f, z), mats[i], (i < 4 ? 0f : 180f) + skew, burnt: i == 2);
            }
        }

        static Transform Car(Transform t, Vector3 p, Material body, float yaw, bool burnt = false)
        {
            var root = Group(t, burnt ? "BurntCar" : "Car");
            root.localPosition = p;
            root.localRotation = Quaternion.Euler(0f, yaw, 0f);
            Cube(root, "Body", new Vector3(0f, 0.72f, 0f), new Vector3(1.9f, 0.72f, 4.3f), body);
            Cube(root, "Hood", new Vector3(0f, 1.1f, 1.45f), new Vector3(1.86f, 0.06f, 1.3f), body, false);
            Cube(root, "Cabin", new Vector3(0f, 1.42f, -0.3f), new Vector3(1.66f, 0.62f, 2.2f), burnt ? carBurnt : glass, false);
            Cube(root, "Roof", new Vector3(0f, 1.75f, -0.35f), new Vector3(1.6f, 0.06f, 1.9f), body, false);
            Cube(root, "BumperF", new Vector3(0f, 0.5f, 2.18f), new Vector3(1.94f, 0.22f, 0.12f), burnt ? carBurnt : carBlack, false);
            Cube(root, "BumperR", new Vector3(0f, 0.5f, -2.18f), new Vector3(1.94f, 0.22f, 0.12f), burnt ? carBurnt : carBlack, false);
            if (!burnt)
            {
                Cube(root, "LampL", new Vector3(-0.65f, 0.8f, 2.16f), new Vector3(0.36f, 0.14f, 0.04f), headlight, false);
                Cube(root, "LampR", new Vector3(0.65f, 0.8f, 2.16f), new Vector3(0.36f, 0.14f, 0.04f), headlight, false);
            }
            for (int i = 0; i < 4; i++)
            {
                float x = i % 2 == 0 ? -0.88f : 0.88f;
                float z = i < 2 ? 1.35f : -1.35f;
                var w = Prim(PrimitiveType.Cylinder, root, "Wheel", new Vector3(x, burnt ? 0.28f : 0.36f, z),
                    new Vector3(0.7f, 0.12f, 0.7f), tire, false);
                w.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            }
            if (burnt) Fire(root, new Vector3(0f, 1.5f, 0.2f), 1.5f);
            return root;
        }

        static void BuildBenches(Transform t)
        {
            float z = -BuildingD * 0.5f - 13f;
            for (int i = -1; i <= 1; i += 2)
            {
                var root = Group(t, "Bench");
                root.localPosition = new Vector3(i * 9f, 0f, z);
                Cube(root, "Seat", new Vector3(0f, 0.45f, 0f), new Vector3(2.2f, 0.08f, 0.6f), wood);
                Cube(root, "Back", new Vector3(0f, 0.8f, 0.27f), new Vector3(2.2f, 0.5f, 0.06f), wood, false);
                Cube(root, "LegL", new Vector3(-0.95f, 0.22f, 0f), new Vector3(0.08f, 0.45f, 0.5f), metal, false);
                Cube(root, "LegR", new Vector3(0.95f, 0.22f, 0f), new Vector3(0.08f, 0.45f, 0.5f), metal, false);
            }
            // flower beds in the plaza: soil and dry plants
            for (int i = -1; i <= 1; i += 2)
            {
                var c = new Vector3(i * 7f, 0f, -BuildingD * 0.5f - 7f);
                Cube(t, "FlowerBed", c + new Vector3(0f, 0.25f, 0f), new Vector3(4f, 0.5f, 2f), brick);
                Cube(t, "Soil", c + new Vector3(0f, 0.51f, 0f), new Vector3(3.6f, 0.04f, 1.6f), soil, false);
                var rng = new System.Random(i + 10);
                for (int k = 0; k < 6; k++)
                    Prim(PrimitiveType.Sphere, t, "Shrub", c + new Vector3(R(rng, -1.4f, 1.4f), 0.75f, R(rng, -0.5f, 0.5f)),
                        Vector3.one * R(rng, 0.5f, 0.8f), k % 2 == 0 ? leavesDark : leavesAutumn, false);
            }
        }

        // ------------------------------------------------------------------ outbreak dressing

        static void BuildOutbreak(Transform t)
        {
            float frontZ = -BuildingD * 0.5f;

            // burning oil barrels around the yard
            var barrels = new[]
            {
                new Vector3(-12.5f, 0f, frontZ - 17.5f), new Vector3(12.5f, 0f, frontZ - 17.5f), new Vector3(6.5f, 0f, Fence - 6f),
                new Vector3(Fence - 6f, 0f, 6.5f), new Vector3(-Fence + 6f, 0f, -6.5f), new Vector3(-24f, 0f, -33f),
                new Vector3(26f, 0f, -26f),
            };
            foreach (var p in barrels) Barrel(t, p, true);
            // some cold barrels and crates as clutter
            var rng = new System.Random(41);
            var clutter = new[]
            {
                new Vector3(-31f, 0f, -19f), new Vector3(31f, 0f, 19f), new Vector3(-31f, 0f, 19f), new Vector3(31f, 0f, -19f),
                new Vector3(-9f, 0f, Fence - 4f), new Vector3(Fence - 4f, 0f, -10f), new Vector3(-Fence + 4f, 0f, 10f),
            };
            foreach (var c in clutter)
            {
                Barrel(t, c + new Vector3(1.4f, 0f, 0.6f), false);
                CrateStack(t, c, rng);
            }

            // sandbag walls guarding the entrance plaza (middle left open)
            Sandbags(t, new Vector3(-9f, 0f, frontZ - 16f), 6f, 0f);
            Sandbags(t, new Vector3(9f, 0f, frontZ - 16f), 6f, 0f);
            Sandbags(t, new Vector3(-12.4f, 0f, frontZ - 12.5f), 6f, 90f);
            Sandbags(t, new Vector3(12.4f, 0f, frontZ - 12.5f), 6f, 90f);

            // crashed burning car beside the north road, police car at the east gate
            Car(t, new Vector3(-8.5f, 0f, Fence - 14f), carBurnt, 38f, burnt: true);
            PoliceCar(t, new Vector3(Fence - 12f, 0f, -9.5f), 62f);
            Car(t, new Vector3(-Fence + 13f, 0f, 9.5f), carWhite, -112f);

            // blood on the ground: along the gate roads, by the building and the entrance
            for (int i = 0; i < 40; i++)
            {
                Vector3 p;
                switch (i % 5)
                {
                    case 0: p = new Vector3(R(rng, -4f, 4f), 0f, R(rng, Fence - 18f, Fence + 6f)); break;
                    case 1: p = new Vector3(R(rng, Fence - 18f, Fence + 6f), 0f, R(rng, -4f, 4f)); break;
                    case 2: p = new Vector3(R(rng, -Fence - 6f, -Fence + 18f), 0f, R(rng, -4f, 4f)); break;
                    case 3:
                        p = new Vector3(R(rng, -BuildingW * 0.5f - 3f, BuildingW * 0.5f + 3f), 0f,
                            rng.NextDouble() < 0.5 ? frontZ - R(rng, 1f, 3.5f) : -frontZ + R(rng, 1f, 3.5f));
                        break;
                    default: p = new Vector3(R(rng, -12f, 12f), 0f, R(rng, frontZ - 16f, frontZ - 3f)); break;
                }
                float s = R(rng, 0.8f, 2.6f);
                Prim(PrimitiveType.Quad, t, "Blood", new Vector3(p.x, 0.035f + i * 0.0002f, p.z), new Vector3(s, s, 1f), blood, false,
                    Layers.Environment, new Vector3(90f, R(rng, 0f, 360f), 0f)).GetComponent<MeshRenderer>().shadowCastingMode =
                    ShadowCastingMode.Off;
            }

            // low mist rolling in at the gates where the dead come from
            Mist(t, new Vector3(0f, 0.7f, Fence + 9f), new Vector3(34f, 1f, 14f));
            Mist(t, new Vector3(Fence + 9f, 0.7f, 0f), new Vector3(14f, 1f, 34f));
            Mist(t, new Vector3(-Fence - 9f, 0.7f, 0f), new Vector3(14f, 1f, 34f));
            Mist(t, new Vector3(-30f, 0.6f, 30f), new Vector3(30f, 1f, 22f));
        }

        static void Barrel(Transform t, Vector3 p, bool burning)
        {
            var root = Group(t, burning ? "FireBarrel" : "Barrel");
            root.localPosition = p;
            Prim(PrimitiveType.Cylinder, root, "Drum", new Vector3(0f, 0.45f, 0f), new Vector3(0.6f, 0.45f, 0.6f), barrel, true);
            Prim(PrimitiveType.Cylinder, root, "Rim", new Vector3(0f, 0.9f, 0f), new Vector3(0.63f, 0.02f, 0.63f), metal, false);
            Prim(PrimitiveType.Cylinder, root, "Hoop", new Vector3(0f, 0.3f, 0f), new Vector3(0.62f, 0.025f, 0.62f), metal, false);
            if (burning) Fire(root, new Vector3(0f, 0.9f, 0f), 1f);
        }

        static void CrateStack(Transform t, Vector3 p, System.Random rng)
        {
            var root = Group(t, "Crates");
            root.localPosition = p;
            root.localRotation = Quaternion.Euler(0f, R(rng, 0f, 90f), 0f);
            Cube(root, "Crate", new Vector3(0f, 0.45f, 0f), Vector3.one * 0.9f, crate);
            Cube(root, "Crate", new Vector3(0.95f, 0.4f, 0.1f), Vector3.one * 0.8f, crate, true, R(rng, -15f, 15f));
            Cube(root, "Crate", new Vector3(0.3f, 1.25f, 0.05f), Vector3.one * 0.7f, crate, true, R(rng, -20f, 20f));
        }

        static void Sandbags(Transform t, Vector3 center, float length, float yaw)
        {
            var root = Group(t, "Sandbags");
            root.localPosition = center;
            root.localRotation = Quaternion.Euler(0f, yaw, 0f);
            var block = new GameObject("Blocker");
            block.transform.SetParent(root, false);
            block.transform.localPosition = new Vector3(0f, 0.45f, 0f);
            block.layer = Layers.Environment;
            block.AddComponent<BoxCollider>().size = new Vector3(length, 0.9f, 0.7f);
            Static(block);
            var bag = BlockoutMeshes.Box(new Vector3(0.62f, 0.24f, 0.36f));
            for (int row = 0; row < 3; row++)
            {
                float off = row % 2 == 0 ? 0f : 0.31f;
                for (float x = -length * 0.5f + 0.31f + off; x < length * 0.5f - 0.2f; x += 0.62f)
                {
                    float jitter = Mathf.Sin(x * 12.9898f + row * 78.233f) * 0.5f;
                    MeshObj(root, "Bag", bag, new Vector3(x, 0.12f + row * 0.25f, (row == 2 ? 0.05f : 0f) + jitter * 0.04f),
                        Quaternion.Euler(jitter * 3f, jitter * 8f, jitter * 2f), sandbag);
                }
            }
        }

        static void PoliceCar(Transform t, Vector3 p, float yaw)
        {
            var root = Car(t, p, carWhite, yaw);
            root.name = "PoliceCar";
            Cube(root, "DoorStripeL", new Vector3(-0.96f, 0.8f, 0f), new Vector3(0.02f, 0.3f, 2.4f), carBlack, false);
            Cube(root, "DoorStripeR", new Vector3(0.96f, 0.8f, 0f), new Vector3(0.02f, 0.3f, 2.4f), carBlack, false);
            Cube(root, "LightBar", new Vector3(0f, 1.82f, -0.3f), new Vector3(1.2f, 0.06f, 0.24f), carBlack, false);
            var red = Cube(root, "BarRed", new Vector3(-0.32f, 1.9f, -0.3f), new Vector3(0.5f, 0.12f, 0.2f), policeRed, false);
            var blue = Cube(root, "BarBlue", new Vector3(0.32f, 1.9f, -0.3f), new Vector3(0.5f, 0.12f, 0.2f), policeBlue, false);
            var lr = PointLight(root, "RedLight", new Vector3(-0.5f, 2.3f, -0.3f), new Color(1f, 0.08f, 0.05f), 9f, 16f);
            var lb = PointLight(root, "BlueLight", new Vector3(0.5f, 2.3f, -0.3f), new Color(0.1f, 0.25f, 1f), 11f, 16f);
            Flicker(lr, LightFlicker.Mode.Strobe, 1.6f, 0f, red.GetComponent<MeshRenderer>(), policeRed, policeOff);
            Flicker(lb, LightFlicker.Mode.Strobe, 1.6f, 0.5f, blue.GetComponent<MeshRenderer>(), policeBlue, policeOff);
            // door left open
            Cube(root, "OpenDoor", new Vector3(-1.45f, 0.95f, 0.55f), new Vector3(0.06f, 0.95f, 1.1f), carWhite, false, -55f);
        }

        // ------------------------------------------------------------------ particles

        static ParticleSystem Particles(Transform parent, string name, Vector3 pos, Material mat, int max, float rate,
            Vector2 life, Vector2 size, Vector2 speed, float gravity, Gradient color, AnimationCurve sizeCurve,
            ParticleSystemShapeType shape, Vector3 shapeScale, float coneAngle = 10f, float noise = 0f, bool prewarm = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = prewarm;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = max;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            var emission = ps.emission;
            emission.rateOverTime = rate;
            var sh = ps.shape;
            sh.shapeType = shape;
            sh.angle = coneAngle;
            sh.radius = shapeScale.x;
            sh.scale = shape == ParticleSystemShapeType.Box ? shapeScale : Vector3.one;
            sh.rotation = shape == ParticleSystemShapeType.Box ? Vector3.zero : new Vector3(-90f, 0f, 0f);
            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = color;
            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);
            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
            if (noise > 0f)
            {
                var n = ps.noise;
                n.enabled = true;
                n.strength = noise;
                n.frequency = 0.4f;
                n.quality = ParticleSystemNoiseQuality.Low;
            }
            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mat;
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;
            return ps;
        }

        static Gradient Grad((Color c, float t)[] colors, (float a, float t)[] alphas)
        {
            var g = new Gradient();
            var ck = new GradientColorKey[colors.Length];
            for (int i = 0; i < colors.Length; i++) ck[i] = new GradientColorKey(colors[i].c, colors[i].t);
            var ak = new GradientAlphaKey[alphas.Length];
            for (int i = 0; i < alphas.Length; i++) ak[i] = new GradientAlphaKey(alphas[i].a, alphas[i].t);
            g.SetKeys(ck, ak);
            return g;
        }

        /// <summary>Flames, smoke column, embers and a flickering light.</summary>
        static void Fire(Transform parent, Vector3 pos, float scale)
        {
            var root = new GameObject("Fire");
            root.transform.SetParent(parent, false);
            root.transform.localPosition = pos;
            var tr = root.transform;
            Particles(tr, "Flames", Vector3.zero, flame, 70, 34f * scale, new Vector2(0.45f, 0.85f) * Mathf.Sqrt(scale),
                new Vector2(0.45f, 0.85f) * scale, new Vector2(0.6f, 1.3f) * Mathf.Sqrt(scale), -0.1f,
                Grad(new[] { (new Color(1f, 0.9f, 0.6f), 0f), (new Color(1f, 0.5f, 0.15f), 0.35f), (new Color(0.7f, 0.15f, 0.04f), 1f) },
                    new[] { (0f, 0f), (1f, 0.1f), (0.75f, 0.5f), (0f, 1f) }),
                new AnimationCurve(new Keyframe(0f, 0.7f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.25f)),
                ParticleSystemShapeType.Cone, new Vector3(0.22f * scale, 0f, 0f), 8f);
            Particles(tr, "Smoke", new Vector3(0f, 0.6f * scale, 0f), smoke, 60, 7f * scale, new Vector2(4f, 7f),
                new Vector2(0.9f, 1.5f) * scale, new Vector2(1f, 1.8f), -0.05f,
                Grad(new[] { (Color.white, 0f), (Color.white, 1f) }, new[] { (0f, 0f), (0.8f, 0.12f), (0.35f, 0.6f), (0f, 1f) }),
                new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(1f, 3.2f)),
                ParticleSystemShapeType.Cone, new Vector3(0.25f * scale, 0f, 0f), 12f, 0.35f);
            Particles(tr, "Embers", Vector3.zero, ember, 40, 9f * scale, new Vector2(1f, 2.4f), new Vector2(0.03f, 0.07f),
                new Vector2(1.5f, 3f), -0.08f,
                Grad(new[] { (new Color(1f, 0.8f, 0.4f), 0f), (new Color(1f, 0.35f, 0.1f), 1f) }, new[] { (1f, 0f), (1f, 0.6f), (0f, 1f) }),
                AnimationCurve.Linear(0f, 1f, 1f, 0.4f), ParticleSystemShapeType.Cone, new Vector3(0.25f * scale, 0f, 0f), 20f, 1.2f);
            var l = PointLight(tr, "FireLight", new Vector3(0f, 0.6f * scale, 0f), new Color(1f, 0.5f, 0.18f), 4.5f * scale,
                9f * Mathf.Sqrt(scale) + 2f);
            Flicker(l, LightFlicker.Mode.Fire, 1f);
        }

        static void Mist(Transform parent, Vector3 pos, Vector3 area)
        {
            Particles(parent, "GroundMist", pos, mist, 11, 0.5f, new Vector2(18f, 26f), new Vector2(7f, 12f), new Vector2(0.12f, 0.35f),
                0f, Grad(new[] { (Color.white, 0f), (Color.white, 1f) }, new[] { (0f, 0f), (1f, 0.3f), (1f, 0.7f), (0f, 1f) }),
                AnimationCurve.Linear(0f, 0.8f, 1f, 1.3f), ParticleSystemShapeType.Box, area);
        }

        // ------------------------------------------------------------------ the university (CampusUniversity.cs)

        static GameObject DamageSmoke(Transform parent, string name, Vector3 pos, bool fire)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            Particles(go.transform, "Smoke", Vector3.zero, smoke, 90, 8f, new Vector2(5f, 8f), new Vector2(1.6f, 2.6f),
                new Vector2(1.5f, 2.6f), -0.04f,
                Grad(new[] { (Color.white, 0f), (Color.white, 1f) }, new[] { (0f, 0f), (0.9f, 0.1f), (0.4f, 0.6f), (0f, 1f) }),
                new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(1f, 3.5f)), ParticleSystemShapeType.Cone,
                new Vector3(0.9f, 0f, 0f), 14f, 0.5f, false);
            if (fire) Fire(go.transform, Vector3.zero, 1.8f);
            go.SetActive(false);
            return go;
        }
    }
}
