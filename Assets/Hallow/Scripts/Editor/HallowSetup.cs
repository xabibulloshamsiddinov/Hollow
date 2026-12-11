using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Hallow.Building;
using Hallow.Combat;
using Hallow.Core;
using Hallow.Enemies;
using Hallow.Net;
using Hallow.Player;
using Hallow.UI;
using Hallow.Util;
using Unity.AI.Navigation;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Hallow.EditorTools
{
    static class Ser
    {
        public static void Edit(Object target, Action<SerializedObject> edit)
        {
            var so = new SerializedObject(target);
            edit(so);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static SerializedProperty P(SerializedObject so, string name) =>
            so.FindProperty(name) ?? throw new Exception($"{so.targetObject.GetType().Name}.{name} not found");

        public static void Ref(this SerializedObject so, string name, Object v) => P(so, name).objectReferenceValue = v;
        public static void Num(this SerializedObject so, string name, float v) => P(so, name).floatValue = v;
        public static void Int(this SerializedObject so, string name, int v) => P(so, name).intValue = v;
        public static void Bool(this SerializedObject so, string name, bool v) => P(so, name).boolValue = v;
        public static void Enum(this SerializedObject so, string name, int v) => P(so, name).enumValueIndex = v;
        public static void Vec(this SerializedObject so, string name, Vector3 v) => P(so, name).vector3Value = v;
        public static void Str(this SerializedObject so, string name, string v) => P(so, name).stringValue = v;
        public static void Box(this SerializedObject so, string name, Bounds v) => P(so, name).boundsValue = v;

        public static void Refs(this SerializedObject so, string name, IList<Object> values)
        {
            var p = P(so, name);
            p.arraySize = values.Count;
            for (int i = 0; i < values.Count; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
    }

    /// <summary>Builds the whole playable project from code: layers, settings, data assets,
    /// animator controllers, prefabs, the MainMenu and Campus scenes, NavMesh and build list.
    /// Menu: Hallow > Setup Project. Batch: -executeMethod Hallow.EditorTools.HallowSetup.Run</summary>
    public static class HallowSetup
    {
        const string Data = "Assets/Hallow/Data";
        const string PrefabDir = "Assets/Hallow/Prefabs";
        const string SceneDir = "Assets/Hallow/Scenes";
        const string UiDir = "Assets/Hallow/UI";
        public const string MenuScenePath = SceneDir + "/MainMenu.unity";
        public const string CampusScenePath = SceneDir + "/Campus.unity";

        static readonly (string folder, ZombieKind kind)[] ZombieModels =
        {
            ("ZombieWalker", ZombieKind.Walker), ("ZombieTank", ZombieKind.Tank),
            ("ZombieSpitter", ZombieKind.Spitter), ("ZombieBoss", ZombieKind.Boss),
        };
        static readonly string[] PlayerModels = { "PlayerFemale", "PlayerHarry" };

        class Fx
        {
            public Material sleeve, glove, lens, redDot;
            public Material tracer, turretTracer, blood, dust, acid, fire, ghostOk, ghostBad, gun, gunDark, turret, turretDark,
                wood, sandbag, steel;
        }

        static void Log(string s) => Debug.Log("[HallowSetup] " + s);

        [MenuItem("Hallow/Setup Project")]
        public static void Run()
        {
            try
            {
                Log("start");
                SetupLayers();
                SetupPlayerSettings();
                foreach (var (folder, _) in ZombieModels) CharacterAssets.PrepareMaterials(folder);
                foreach (var p in PlayerModels) CharacterAssets.PrepareMaterials(p);
                ReportMaterials();
                ProceduralTextures.Generate();
                TuneRenderer();
                NatureAssets.Prepare();
                WeaponAssets.Prepare();
                var fx = FxMaterials();
                var config = BuildData();
                var zombies = BuildZombiePrefabs(config);
                var buildables = BuildBuildablePrefabs(config, fx);
                var player = BuildPlayerPrefab(fx, false);
                var bot = BuildPlayerPrefab(fx, true);
                var gift = BuildGiftPrefab();
                AssetDatabase.SaveAssets();

                var all = new List<GameObject>(zombies) { player, bot, gift };
                all.AddRange(buildables);
                foreach (var go in all) RefreshNetworkHash(go);
                var list = BuildPrefabList(all);

                var (panel, sheet) = BuildUiAssets();
                BuildMenuScene(list, panel, sheet);
                BuildCampusScene(config, player, bot, gift, zombies, fx, panel, sheet);
                EditorBuildSettings.scenes = new[]
                {
                    new EditorBuildSettingsScene(MenuScenePath, true),
                    new EditorBuildSettingsScene(CampusScenePath, true),
                };
                AssetDatabase.SaveAssets();
                Log("done");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        // ------------------------------------------------------------------ settings

        static void SetupLayers()
        {
            var tm = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tm.FindProperty("layers");
            for (int i = 6; i < Layers.Names.Length; i++) layers.GetArrayElementAtIndex(i).stringValue = Layers.Names[i];
            tm.ApplyModifiedPropertiesWithoutUndo();
            for (int i = 0; i < 32; i++) Physics.IgnoreLayerCollision(Layers.Ghost, i, true);
            // players go in and out through the outer doors; zombies are kept out by the doors' navmesh seal
            Physics.IgnoreLayerCollision(Layers.Door, Layers.Player, true);
        }

        static void SetupPlayerSettings()
        {
            PlayerSettings.companyName = "Hallow Team";
            PlayerSettings.productName = "Hallow";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, "uz.hallow.campusdefense");
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.runInBackground = true;
            PlayerSettings.visibleInBackground = true;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1080;
            PlayerSettings.forceSingleInstance = false;
            PlayerSettings.usePlayerLog = true;
        }

        static void ReportMaterials()
        {
            foreach (var name in ZombieModels.Select(z => z.folder).Concat(PlayerModels))
            foreach (var m in CharacterAssets.Materials(name))
            {
                if (m == null) continue;
                var tex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : null;
                Log($"material {name}/{m.name}: shader={m.shader.name} surface={(m.HasProperty("_Surface") ? m.GetFloat("_Surface") : -1)} " +
                    $"clip={(m.HasProperty("_AlphaClip") ? m.GetFloat("_AlphaClip") : -1)} base={(tex != null ? tex.name : "-")}");
            }
        }

        static Fx FxMaterials()
        {
            return new Fx
            {
                tracer = EditorMaterials.Unlit("FxTracer", new Color(4f, 3.2f, 1.6f)),
                turretTracer = EditorMaterials.Unlit("FxTracerTurret", new Color(4f, 1.8f, 0.6f)),
                blood = EditorMaterials.Unlit("FxBlood", new Color(0.35f, 0.02f, 0.02f)),
                dust = EditorMaterials.Unlit("FxDust", new Color(0.5f, 0.46f, 0.4f)),
                acid = EditorMaterials.Unlit("FxAcid", new Color(0.5f, 2.2f, 0.25f)),
                fire = EditorMaterials.Unlit("FxFire", new Color(3.5f, 1.6f, 0.4f)),
                ghostOk = EditorMaterials.Unlit("GhostValid", new Color(0.2f, 1f, 0.35f, 0.35f), true),
                ghostBad = EditorMaterials.Unlit("GhostInvalid", new Color(1f, 0.15f, 0.1f, 0.35f), true),
                gun = EditorMaterials.LitTex("GunMetal", ProceduralTextures.Metal, ProceduralTextures.MetalN, 0.35f,
                    new Color(0.95f, 0.95f, 1f), 0.6f, 0.85f, 0.6f),
                gunDark = EditorMaterials.LitTex("GunPolymer", ProceduralTextures.Concrete, ProceduralTextures.ConcreteN, 0.25f,
                    new Color(0.16f, 0.16f, 0.15f), 0.32f, 0f, 0.5f),
                sleeve = EditorMaterials.LitTex("ArmSleeve", ProceduralTextures.Concrete, ProceduralTextures.ConcreteN, 0.2f,
                    new Color(0.36f, 0.38f, 0.28f), 0.08f),
                glove = EditorMaterials.Lit("ArmGlove", new Color(0.035f, 0.035f, 0.035f), 0.35f),
                lens = EditorMaterials.Lit("OpticLens", new Color(0.02f, 0.05f, 0.08f), 0.97f, 0.6f),
                redDot = EditorMaterials.Unlit("OpticDot", new Color(6f, 0.2f, 0.1f)),
                turret = EditorMaterials.Lit("TurretOlive", new Color(0.3f, 0.34f, 0.22f), 0.35f, 0.5f),
                turretDark = EditorMaterials.Lit("TurretDark", new Color(0.14f, 0.15f, 0.14f), 0.4f, 0.7f),
                wood = EditorMaterials.Lit("BarricadeWood", new Color(0.42f, 0.29f, 0.17f), 0.1f),
                sandbag = EditorMaterials.Lit("Sandbag", new Color(0.55f, 0.48f, 0.34f), 0.05f),
                steel = EditorMaterials.Lit("SteelBeam", new Color(0.3f, 0.3f, 0.32f), 0.4f, 0.8f),
            };
        }

        // ------------------------------------------------------------------ data

        static T Asset<T>(string path) where T : ScriptableObject
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (a != null) return a;
            // a file of the wrong type (or with a missing script) is replaced
            if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            a = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(a, path);
            return a;
        }

        static GameConfig BuildData()
        {
            var config = Asset<GameConfig>($"{Data}/GameConfig.asset");
            config.buildingMaxHp = 2000f;
            config.playerMaxHp = 100f;
            config.respawnSeconds = 10f;
            config.startCoins = 500; // the first horde wave needs a few turrets on day one
            config.firstBuildPhase = 30f;
            config.buildPhase = 20f;
            config.maxAliveZombies = 90; // 10x zombies: a constant stream, capped for the frame rate

            // --- zombies
            config.zombies = new List<ZombieDefinition>();
            foreach (var (folder, kind) in ZombieModels)
            {
                var d = Asset<ZombieDefinition>($"{Data}/Zombies/{kind}.asset");
                d.kind = kind;
                d.aggroRadius = 8f;
                d.structureRadius = 6f;
                d.ranged = false;
                switch (kind)
                {
                    case ZombieKind.Walker:
                        Stats(d, "Oddiy zombi", 100, 2.6f, 10, 1.7f, 1.0f, 4, 1.0f);
                        break;
                    case ZombieKind.Tank:
                        Stats(d, "Politsiyachi (tank)", 400, 2.0f, 25, 2.0f, 1.4f, 12, 1.12f);
                        break;
                    case ZombieKind.Spitter:
                        Stats(d, "Tupuruvchi", 80, 2.7f, 12, 1.7f, 3.0f, 8, 1.0f);
                        d.ranged = true;
                        d.preferredRange = 18f;
                        d.projectileSpeed = 14f;
                        d.projectileSplash = 1.6f;
                        break;
                    case ZombieKind.Boss:
                        Stats(d, "Elvis (BOSS)", 3000, 1.9f, 40, 2.8f, 1.6f, 300, 1.2f);
                        d.aggroRadius = 10f;
                        d.structureRadius = 7f;
                        d.slamRadius = 4.5f;
                        d.slamDamage = 35f;
                        d.slamCooldown = 6f;
                        break;
                }
                var meta = CharacterAssets.Meta(folder);
                var walk = meta?.Get("Walk");
                var attack = meta?.Get("Attack");
                var special = meta?.Get("Spit") ?? meta?.Get("Slam");
                var death = meta?.Get("Death");
                d.walkGroundSpeed = (walk != null && walk.groundSpeed > 0.05f ? walk.groundSpeed : 1f) * d.modelScale;
                d.attackClipSeconds = attack?.seconds ?? 1f;
                d.attackHitTime = attack != null && attack.events.Count > 0 ? attack.events.Values.First() : 0.45f;
                d.specialClipSeconds = special?.seconds ?? 1f;
                d.specialEventTime = special != null && special.events.Count > 0 ? special.events.Values.First() : 0.5f;
                d.deathClipSeconds = death?.seconds ?? 1.6f;
                EditorUtility.SetDirty(d);
                config.zombies.Add(d);
            }

            // --- buildables
            config.buildables = new List<BuildableDefinition>
            {
                Buildable(BuildKind.MgTurret, "Pulemyot turret", 100, 250, new Vector3(1.4f, 1.8f, 1.4f), 15f, 8f, 6f, 0f),
                Buildable(BuildKind.Cannon, "To'p", 200, 300, new Vector3(1.8f, 1.8f, 1.8f), 20f, 60f, 0.6f, 3f),
                Buildable(BuildKind.Barricade, "Barrikada", 50, 300, new Vector3(3f, 1.3f, 0.7f), 0f, 0f, 0f, 0f),
            };

            // --- waves: walkers, tanks, spitters, bosses. A horde (10x the first design) where every kind of the
            // user's zombies shows up from the first wave on; Elvis comes in waves 3, 5, 7, 8, 9 and 10.
            int[,] table =
            {
                { 40, 10, 10, 0 }, { 60, 20, 20, 0 }, { 70, 20, 20, 1 }, { 80, 25, 30, 0 }, { 70, 25, 25, 3 },
                { 110, 40, 40, 0 }, { 140, 40, 50, 1 }, { 150, 60, 60, 2 }, { 170, 70, 70, 2 }, { 160, 60, 60, 3 },
            };
            float[] interval = { 0.16f, 0.55f, 0.5f, 4f };
            config.waves = new List<WaveConfig>();
            for (int w = 0; w < table.GetLength(0); w++)
            {
                var wc = Asset<WaveConfig>($"{Data}/Waves/Wave{w + 1:00}.asset");
                wc.number = w + 1;
                wc.clearBonus = 50 + 10 * (w + 1);
                wc.entries = new List<WaveEntry>();
                for (int k = 0; k < 4; k++)
                    if (table[w, k] > 0)
                        wc.entries.Add(new WaveEntry { kind = (ZombieKind)k, count = table[w, k], interval = interval[k] });
                EditorUtility.SetDirty(wc);
                config.waves.Add(wc);
            }
            EditorUtility.SetDirty(config);
            AssetDatabase.SaveAssets();
            return config;
        }

        static void Stats(ZombieDefinition d, string name, float hp, float speed, float dmg, float range, float cooldown, int reward,
            float scale)
        {
            d.displayName = name;
            d.maxHp = hp;
            d.moveSpeed = speed;
            d.attackDamage = dmg;
            d.attackRange = range;
            d.attackCooldown = cooldown;
            d.reward = reward;
            d.modelScale = scale;
        }

        static BuildableDefinition Buildable(BuildKind kind, string name, int cost, float hp, Vector3 size, float range, float damage,
            float rate, float aoe)
        {
            var b = Asset<BuildableDefinition>($"{Data}/Buildables/{kind}.asset");
            b.kind = kind;
            b.displayName = name;
            b.cost = cost;
            b.maxHp = hp;
            b.size = size;
            b.range = range;
            b.damage = damage;
            b.fireRate = rate;
            b.aoeRadius = aoe;
            EditorUtility.SetDirty(b);
            return b;
        }

        // ------------------------------------------------------------------ prefabs

        static GameObject SavePrefab(GameObject root, string name)
        {
            Directory.CreateDirectory(PrefabDir);
            string path = $"{PrefabDir}/{name}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        static void SetLayer(GameObject go, int layer)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        }

        static GameObject Part(Transform parent, PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material m,
            Vector3 euler = default)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = m;
            return go;
        }

        static Transform Empty(Transform parent, string name, Vector3 pos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            return go.transform;
        }

        /// <summary>Instantiate a character FBX, hook up its controller and make it face +Z.</summary>
        static GameObject CharacterModel(string folder, Transform parent, AnimatorController ctrl, float scale)
        {
            var model = (GameObject)PrefabUtility.InstantiatePrefab(CharacterAssets.Model(folder));
            model.name = "Model_" + folder;
            model.transform.SetParent(parent, false);
            model.transform.localScale = Vector3.one * scale;
            var anim = model.GetComponent<Animator>();
            if (anim == null) anim = model.AddComponent<Animator>();
            anim.runtimeAnimatorController = ctrl;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.updateWhenOffscreen = false;

            // toes must point to +Z (Unity forward); otherwise turn the model around
            var bones = model.GetComponentsInChildren<Transform>(true);
            var foot = bones.FirstOrDefault(b => b.name == "LeftFoot");
            var toe = bones.FirstOrDefault(b => b.name == "LeftToeBase");
            var lhand = bones.FirstOrDefault(b => b.name == "LeftHand");
            Vector3 L(Vector3 p) => parent != null ? parent.InverseTransformPoint(p) : p;
            if (foot != null && toe != null)
            {
                Vector3 d = L(toe.position) - L(foot.position);
                Log($"{folder}: toe-foot local delta {d} lefthand x {(lhand != null ? L(lhand.position).x : 0f):0.00}");
                if (d.z < 0f)
                {
                    model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                    Log($"{folder}: model faced -Z, rotated 180");
                }
            }
            else Log($"{folder}: LeftFoot/LeftToeBase not found, facing not checked");

            var smrs = model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var lods = model.GetComponentsInChildren<LODGroup>(true);
            string tris = string.Join(", ", smrs.Select(s =>
                $"{s.name}:{(s.sharedMesh != null ? s.sharedMesh.triangles.Length / 3 : 0)}"));
            Log($"{folder}: LODGroups {lods.Length} ({string.Join("/", lods.Select(l => l.lodCount))}) renderers [{tris}]");
            return model;
        }

        static List<GameObject> BuildZombiePrefabs(GameConfig config)
        {
            var result = new List<GameObject>();
            foreach (var (folder, kind) in ZombieModels)
            {
                var def = config.Zombie(kind);
                var ctrl = CharacterAssets.ZombieController(folder);
                var meta = CharacterAssets.Meta(folder);
                float height = (meta?.height ?? 1.8f) * def.modelScale;
                float radius = kind switch { ZombieKind.Tank => 0.45f, ZombieKind.Boss => 0.6f, _ => 0.35f };

                var root = new GameObject("Zombie_" + kind);
                root.AddComponent<NetworkObject>();
                var nt = root.AddComponent<NetworkTransform>();
                nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;
                nt.SyncRotAngleX = false;
                nt.SyncRotAngleZ = false;
                nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
                nt.Interpolate = true;

                var agent = root.AddComponent<NavMeshAgent>();
                agent.radius = radius;
                agent.height = height;
                agent.speed = def.moveSpeed;
                agent.acceleration = 12f;
                agent.angularSpeed = 420f;
                agent.stoppingDistance = 0.5f;
                agent.autoBraking = true;
                agent.obstacleAvoidanceType = ObstacleAvoidanceType.LowQualityObstacleAvoidance;
                agent.avoidancePriority = kind == ZombieKind.Boss ? 20 : kind == ZombieKind.Tank ? 35 : 50;
                agent.enabled = false;

                var cap = root.AddComponent<CapsuleCollider>();
                cap.center = new Vector3(0f, height * 0.5f, 0f);
                cap.height = height;
                cap.radius = radius;

                var health = root.AddComponent<Health>();
                Ser.Edit(health, so =>
                {
                    so.Num("maxHp", def.maxHp);
                    so.Enum("team", (int)Team.Zombies);
                });
                var sync = root.AddComponent<ZombieAnimSync>();
                Ser.Edit(sync, so => so.Num("walkGroundSpeed", def.walkGroundSpeed));
                var ai = root.AddComponent<ZombieAI>();
                Ser.Edit(ai, so => so.Ref("def", def));

                CharacterModel(folder, root.transform, ctrl, def.modelScale);
                SetLayer(root, Layers.Zombie);
                var prefab = SavePrefab(root, "Zombie_" + kind);
                def.prefab = prefab;
                EditorUtility.SetDirty(def);
                result.Add(prefab);
            }
            return result;
        }

        static List<GameObject> BuildBuildablePrefabs(GameConfig config, Fx fx)
        {
            var result = new List<GameObject>();
            foreach (var def in config.buildables)
            {
                var root = new GameObject(def.kind.ToString());
                root.AddComponent<NetworkObject>();
                var box = root.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, def.size.y * 0.5f, 0f);
                box.size = def.size;
                var obstacle = root.AddComponent<NavMeshObstacle>();
                obstacle.shape = NavMeshObstacleShape.Box;
                obstacle.center = box.center;
                obstacle.size = def.size;
                obstacle.carving = true;
                obstacle.carveOnlyStationary = true;
                var health = root.AddComponent<Health>();
                Ser.Edit(health, so =>
                {
                    so.Num("maxHp", def.maxHp);
                    so.Enum("team", (int)Team.Defenders);
                });
                var structure = root.AddComponent<Structure>();
                Ser.Edit(structure, so => so.Ref("def", def));
                var t = root.transform;

                switch (def.kind)
                {
                    case BuildKind.MgTurret:
                    {
                        // the user's machine gun turret (Asset/spec_assets/fixed_machine_gun_turret.glb): the stand stays,
                        // the swivel turns and the gun tilts around the model's own pivots
                        WeaponAssets.Turret(t, out var yaw, out var pitch, out var muzzle);
                        // upgrades: a split armour shield around the barrel (level 2), an extra ammo can and a lamp (level 3)
                        var lv2 = Empty(pitch, "Level2", Vector3.zero);
                        Part(lv2, PrimitiveType.Cube, "ShieldL", new Vector3(-0.2f, 0.26f, 0.5f), new Vector3(0.3f, 0.46f, 0.035f), fx.turretDark);
                        Part(lv2, PrimitiveType.Cube, "ShieldR", new Vector3(0.2f, 0.26f, 0.5f), new Vector3(0.3f, 0.46f, 0.035f), fx.turretDark);
                        Part(lv2, PrimitiveType.Cube, "ShieldLow", new Vector3(0f, 0.1f, 0.5f), new Vector3(0.12f, 0.14f, 0.035f), fx.turretDark);
                        var lv3 = Empty(pitch, "Level3", Vector3.zero);
                        Part(lv3, PrimitiveType.Cube, "AmmoCan", new Vector3(0.24f, 0.12f, -0.18f), new Vector3(0.14f, 0.2f, 0.3f), fx.turret);
                        Part(lv3, PrimitiveType.Cylinder, "Lamp", new Vector3(-0.17f, 0.36f, 0.2f), new Vector3(0.1f, 0.05f, 0.1f), fx.steel,
                            new Vector3(90f, 0f, 0f));
                        lv2.gameObject.SetActive(false);
                        lv3.gameObject.SetActive(false);
                        var turret = root.AddComponent<Turret>();
                        Ser.Edit(turret, so =>
                        {
                            so.Ref("yawPivot", yaw);
                            so.Ref("pitchPivot", pitch);
                            so.Ref("muzzle", muzzle);
                            so.Refs("levelParts", new Object[] { lv2.gameObject, lv3.gameObject });
                        });
                        break;
                    }
                    case BuildKind.Cannon:
                    {
                        Part(t, PrimitiveType.Cube, "Base", new Vector3(0f, 0.2f, 0f), new Vector3(1.6f, 0.4f, 1.6f), fx.turretDark);
                        for (int i = 0; i < 4; i++)
                        {
                            float x = i % 2 == 0 ? -0.75f : 0.75f, z = i < 2 ? -0.55f : 0.55f;
                            Part(t, PrimitiveType.Cylinder, "Wheel", new Vector3(x, 0.3f, z), new Vector3(0.6f, 0.08f, 0.6f), fx.gunDark,
                                new Vector3(0f, 0f, 90f));
                        }
                        var yaw = Empty(t, "YawPivot", new Vector3(0f, 0.95f, 0f));
                        Part(yaw, PrimitiveType.Sphere, "Dome", Vector3.zero, new Vector3(1.1f, 0.8f, 1.1f), fx.turret);
                        var pitch = Empty(yaw, "PitchPivot", new Vector3(0f, 0.12f, 0.2f));
                        Part(pitch, PrimitiveType.Cylinder, "Barrel", new Vector3(0f, 0f, 0.7f), new Vector3(0.26f, 0.62f, 0.26f), fx.turretDark,
                            new Vector3(90f, 0f, 0f));
                        Part(pitch, PrimitiveType.Cylinder, "MuzzleBrake", new Vector3(0f, 0f, 1.32f), new Vector3(0.34f, 0.08f, 0.34f), fx.gun,
                            new Vector3(90f, 0f, 0f));
                        var muzzle = Empty(pitch, "Muzzle", new Vector3(0f, 0f, 1.45f));
                        // upgrades: an armour skirt (level 2), a heavier barrel sleeve and shell racks (level 3)
                        var lv2 = Empty(yaw, "Level2", Vector3.zero);
                        for (int i = 0; i < 6; i++)
                        {
                            float a = i * 60f;
                            var plate = Part(lv2, PrimitiveType.Cube, "Skirt", Quaternion.Euler(0f, a, 0f) * new Vector3(0f, -0.22f, 0.56f),
                                new Vector3(0.6f, 0.34f, 0.05f), fx.turretDark, new Vector3(-12f, a, 0f));
                            plate.name = $"Skirt{i}";
                        }
                        var lv3 = Empty(pitch, "Level3", Vector3.zero);
                        Part(lv3, PrimitiveType.Cylinder, "Sleeve", new Vector3(0f, 0f, 0.5f), new Vector3(0.34f, 0.2f, 0.34f), fx.gun,
                            new Vector3(90f, 0f, 0f));
                        Part(lv3, PrimitiveType.Cube, "ShellRackL", new Vector3(-0.42f, -0.05f, -0.1f), new Vector3(0.12f, 0.24f, 0.4f), fx.turret);
                        Part(lv3, PrimitiveType.Cube, "ShellRackR", new Vector3(0.42f, -0.05f, -0.1f), new Vector3(0.12f, 0.24f, 0.4f), fx.turret);
                        lv2.gameObject.SetActive(false);
                        lv3.gameObject.SetActive(false);
                        var turret = root.AddComponent<Turret>();
                        Ser.Edit(turret, so =>
                        {
                            so.Ref("yawPivot", yaw);
                            so.Ref("pitchPivot", pitch);
                            so.Ref("muzzle", muzzle);
                            so.Num("turnSpeed", 120f);
                            so.Refs("levelParts", new Object[] { lv2.gameObject, lv3.gameObject });
                        });
                        break;
                    }
                    case BuildKind.Barricade:
                    {
                        for (int i = -1; i <= 1; i++)
                        {
                            Part(t, PrimitiveType.Cube, "Sandbag", new Vector3(i * 0.95f, 0.18f, 0.05f), new Vector3(0.92f, 0.34f, 0.55f), fx.sandbag);
                            if (i < 1)
                                Part(t, PrimitiveType.Cube, "Sandbag2", new Vector3(i * 0.95f + 0.48f, 0.5f, 0.05f), new Vector3(0.92f, 0.32f, 0.5f),
                                    fx.sandbag);
                        }
                        Part(t, PrimitiveType.Cube, "Plank1", new Vector3(0f, 0.85f, -0.2f), new Vector3(3f, 0.22f, 0.07f), fx.wood, new Vector3(0f, 0f, 3f));
                        Part(t, PrimitiveType.Cube, "Plank2", new Vector3(0f, 1.15f, -0.2f), new Vector3(3f, 0.22f, 0.07f), fx.wood, new Vector3(0f, 0f, -2f));
                        Part(t, PrimitiveType.Cube, "PostL", new Vector3(-1.4f, 0.65f, -0.25f), new Vector3(0.12f, 1.3f, 0.12f), fx.steel);
                        Part(t, PrimitiveType.Cube, "PostR", new Vector3(1.4f, 0.65f, -0.25f), new Vector3(0.12f, 1.3f, 0.12f), fx.steel);
                        break;
                    }
                }
                SetLayer(root, Layers.Structure);
                var prefab = SavePrefab(root, def.kind.ToString());
                def.prefab = prefab;
                EditorUtility.SetDirty(def);
                result.Add(prefab);
            }
            return result;
        }

        /// <summary>Capsule "bone" from a to b (first-person arms).</summary>
        static void Limb(Transform parent, string name, Vector3 a, Vector3 b, float radius, Material m)
        {
            var go = Part(parent, PrimitiveType.Capsule, name, (a + b) * 0.5f, new Vector3(radius * 2f, (b - a).magnitude * 0.5f, radius * 2f), m);
            go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, b - a);
            go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
        }

        static void FirstPersonArms(Transform rifle, Fx fx, float fore)
        {
            var arms = Empty(rifle, "Arms", Vector3.zero);
            // the gun's root carries the model's axis fix: lay the arms out in the gun frame (barrel along +Z)
            arms.localRotation = Quaternion.Inverse(rifle.localRotation);
            var rs = rifle.localScale;
            arms.localScale = new Vector3(1f / rs.x, 1f / rs.y, 1f / rs.z);
            // right hand on the grip, forearm back towards the camera
            Part(arms, PrimitiveType.Cube, "RightHand", new Vector3(0.004f, 0.01f, -0.012f), new Vector3(0.065f, 0.085f, 0.1f), fx.glove,
                new Vector3(-18f, 0f, 0f));
            Part(arms, PrimitiveType.Cube, "RightFingers", new Vector3(-0.006f, 0.045f, 0.04f), new Vector3(0.05f, 0.03f, 0.05f), fx.glove,
                new Vector3(-10f, 0f, 0f));
            Limb(arms, "RightForearm", new Vector3(0.012f, -0.03f, -0.06f), new Vector3(0.1f, -0.2f, -0.34f), 0.042f, fx.sleeve);
            Limb(arms, "RightCuff", new Vector3(0.008f, -0.02f, -0.045f), new Vector3(0.02f, -0.045f, -0.09f), 0.04f, fx.glove);
            // left hand under the handguard
            Part(arms, PrimitiveType.Cube, "LeftHand", new Vector3(-0.012f, 0.06f, fore), new Vector3(0.075f, 0.05f, 0.11f), fx.glove,
                new Vector3(0f, 0f, -12f));
            Part(arms, PrimitiveType.Cube, "LeftThumb", new Vector3(-0.04f, 0.115f, fore - 0.01f), new Vector3(0.02f, 0.02f, 0.07f), fx.glove);
            Limb(arms, "LeftForearm", new Vector3(-0.03f, 0.035f, fore - 0.03f), new Vector3(-0.27f, -0.17f, 0.06f), 0.045f, fx.sleeve);
            Limb(arms, "LeftCuff", new Vector3(-0.025f, 0.045f, fore - 0.02f), new Vector3(-0.07f, 0.005f, fore - 0.08f), 0.043f, fx.glove);
            foreach (var mr in arms.GetComponentsInChildren<MeshRenderer>()) mr.shadowCastingMode = ShadowCastingMode.Off;
        }

        /// <summary>The player prefab, or (bot = true) the AI teammate "PlayerBot": same body, health and
        /// rifle, no camera / first-person rifle, steered by BotBrain on the server.</summary>
        static GameObject BuildPlayerPrefab(Fx fx, bool bot)
        {
            var root = new GameObject(bot ? "PlayerBot" : "Player");
            root.AddComponent<NetworkObject>();
            var nt = root.AddComponent<OwnerNetworkTransform>();
            nt.SyncRotAngleX = false;
            nt.SyncRotAngleZ = false;
            nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
            nt.Interpolate = true;
            var cc = root.AddComponent<CharacterController>();
            cc.center = new Vector3(0f, 0.9f, 0f);
            cc.height = 1.8f;
            cc.radius = 0.35f;
            cc.stepOffset = 0.45f;
            cc.slopeLimit = 50f;
            cc.skinWidth = 0.04f;
            cc.minMoveDistance = 0f;
            var health = root.AddComponent<Health>();
            Ser.Edit(health, so =>
            {
                so.Num("maxHp", 100f);
                so.Enum("team", (int)Team.Defenders);
            });
            var pc = root.AddComponent<PlayerController>();
            var life = root.AddComponent<PlayerLife>();
            var weapon = root.AddComponent<PlayerWeapon>();
            var build = root.AddComponent<BuildController>();
            var visual = root.AddComponent<PlayerVisual>();
            if (bot)
            {
                root.AddComponent<BotBrain>();
                Ser.Edit(life, so => so.Bool("bot", true));
            }

            var camRoot = Empty(root.transform, "CameraRoot", new Vector3(0f, 1.62f, 0f));
            // third-person bodies (host / client; the bot is always the second body) and their rifle
            var female = CharacterModel("PlayerFemale", root.transform, CharacterAssets.PlayerController("PlayerFemale"), 1f);
            var harry = CharacterModel("PlayerHarry", root.transform, CharacterAssets.PlayerController("PlayerHarry"), 1f);
            // the user's guns (Asset/spec_assets), one per weapon tier; the hands carry the active one
            var rifle3P = Empty(root.transform, "Rifle3P", Vector3.zero);
            var guns3P = new List<Object>();
            var muzzles3P = new List<Object>();
            for (int i = 0; i < WeaponAssets.TierModels.Length; i++)
            {
                string model = WeaponAssets.TierModels[i];
                var g = WeaponAssets.Gun(model, rifle3P, "Gun_" + model, out var m3);
                foreach (var mr in g.GetComponentsInChildren<MeshRenderer>()) mr.shadowCastingMode = ShadowCastingMode.On;
                g.gameObject.SetActive(i == 0);
                guns3P.Add(g.gameObject);
                muzzles3P.Add(m3);
            }
            Ser.Edit(visual, so =>
            {
                so.Ref("hostModel", female);
                so.Ref("clientModel", harry);
                so.Ref("rifle", rifle3P);
            });
            Ser.Edit(weapon, so =>
            {
                so.Ref("worldMuzzle", muzzles3P[0]);
                so.Refs("tierParts3P", guns3P);
                so.Refs("tierMuzzles3P", muzzles3P);
            });
            Ser.Edit(build, so =>
            {
                so.Ref("ghostValid", fx.ghostOk);
                so.Ref("ghostInvalid", fx.ghostBad);
            });
            Ser.Edit(pc, so => so.Ref("cameraRoot", camRoot));
            if (bot)
            {
                SetLayer(root, Layers.Player);
                return SavePrefab(root, "PlayerBot");
            }

            var camGo = new GameObject("PlayerCamera");
            camGo.transform.SetParent(camRoot, false);
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 72f;
            cam.nearClipPlane = 0.03f;
            cam.farClipPlane = 500f;
            cam.enabled = false;
            var camData = camGo.AddComponent<UniversalAdditionalCameraData>();
            camData.renderPostProcessing = true;
            camData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            var listener = camGo.AddComponent<AudioListener>();
            listener.enabled = false;

            // first-person rifle
            var vm = Empty(camGo.transform, "ViewModel", new Vector3(0.19f, -0.215f, 0.33f));
            vm.localScale = Vector3.one * 0.82f;
            var vmRifle = Empty(vm, "Rifle", Vector3.zero);
            var guns = new List<Object>();
            var muzzles = new List<Object>();
            for (int i = 0; i < WeaponAssets.TierModels.Length; i++)
            {
                string model = WeaponAssets.TierModels[i];
                var g = WeaponAssets.Gun(model, vmRifle, "Gun_" + model, out var mz);
                foreach (var mr in g.GetComponentsInChildren<MeshRenderer>()) mr.shadowCastingMode = ShadowCastingMode.Off;
                FirstPersonArms(g, fx, WeaponAssets.ForeGrip(model));
                g.gameObject.SetActive(i == 0);
                guns.Add(g.gameObject);
                muzzles.Add(mz);
            }
            var muzzle = (Transform)muzzles[0];
            var lightGo = new GameObject("MuzzleLight");
            lightGo.transform.SetParent(muzzle, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 6f;
            light.intensity = 4f;
            light.color = new Color(1f, 0.7f, 0.35f);
            light.shadows = LightShadows.None;
            light.enabled = false;

            Ser.Edit(pc, so =>
            {
                so.Ref("cam", cam);
                so.Ref("listener", listener);
            });
            Ser.Edit(weapon, so =>
            {
                so.Ref("viewModel", vm);
                so.Ref("muzzle", muzzle);
                so.Ref("muzzleLight", light);
                so.Refs("tierParts", guns);
                so.Refs("tierMuzzles", muzzles);
            });
            SetLayer(root, Layers.Player);
            return SavePrefab(root, "Player");
        }

        /// <summary>The present the festive tree drops (<see cref="GiftBox"/>): a wrapped box with ribbons, a bow
        /// and a warm glow. No collider: it is opened with E, not walked into.</summary>
        static GameObject BuildGiftPrefab()
        {
            var root = new GameObject("GiftBox");
            root.AddComponent<NetworkObject>();
            var paper = EditorMaterials.Lit("GiftPaper", new Color(0.62f, 0.05f, 0.06f), 0.45f, 0f, new Color(0.22f, 0.01f, 0.01f));
            var ribbon = EditorMaterials.Lit("GiftRibbon", new Color(1f, 0.78f, 0.25f), 0.7f, 0.8f, new Color(0.9f, 0.6f, 0.15f));
            var vis = Empty(root.transform, "Visual", Vector3.zero);
            Part(vis, PrimitiveType.Cube, "Box", new Vector3(0f, 0.22f, 0f), new Vector3(0.44f, 0.44f, 0.44f), paper);
            Part(vis, PrimitiveType.Cube, "Lid", new Vector3(0f, 0.46f, 0f), new Vector3(0.48f, 0.08f, 0.48f), paper);
            Part(vis, PrimitiveType.Cube, "RibbonX", new Vector3(0f, 0.25f, 0f), new Vector3(0.5f, 0.52f, 0.07f), ribbon);
            Part(vis, PrimitiveType.Cube, "RibbonZ", new Vector3(0f, 0.25f, 0f), new Vector3(0.07f, 0.52f, 0.5f), ribbon);
            Part(vis, PrimitiveType.Sphere, "BowL", new Vector3(-0.08f, 0.55f, 0f), new Vector3(0.16f, 0.09f, 0.07f), ribbon,
                new Vector3(0f, 0f, 28f));
            Part(vis, PrimitiveType.Sphere, "BowR", new Vector3(0.08f, 0.55f, 0f), new Vector3(0.16f, 0.09f, 0.07f), ribbon,
                new Vector3(0f, 0f, -28f));
            var lightGo = new GameObject("Glow");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 0.75f, 0f);
            var glow = lightGo.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.range = 4.5f;
            glow.intensity = 2.2f;
            glow.color = new Color(1f, 0.72f, 0.35f);
            glow.shadows = LightShadows.None;
            var pt = Empty(root.transform, "Point", new Vector3(0f, 0.4f, 0f));
            var box = root.AddComponent<GiftBox>();
            Ser.Edit(box, so =>
            {
                so.Ref("visual", vis);
                so.Ref("glow", glow);
                so.Ref("point", pt);
            });
            SetLayer(root, Layers.Environment);
            return SavePrefab(root, "GiftBox");
        }

        static void RefreshNetworkHash(GameObject prefab)
        {
            var m = typeof(NetworkObject).GetMethod("OnValidate", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var no in prefab.GetComponentsInChildren<NetworkObject>(true)) m?.Invoke(no, null);
            EditorUtility.SetDirty(prefab);
        }

        static NetworkPrefabsList BuildPrefabList(List<GameObject> prefabs)
        {
            string path = $"{Data}/HallowNetworkPrefabs.asset";
            AssetDatabase.DeleteAsset(path);
            var list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
            foreach (var p in prefabs) list.Add(new NetworkPrefab { Prefab = p });
            AssetDatabase.CreateAsset(list, path);
            EditorUtility.SetDirty(list);
            AssetDatabase.SaveAssets();
            return list;
        }

        // ------------------------------------------------------------------ UI assets

        static (PanelSettings, StyleSheet) BuildUiAssets()
        {
            string themePath = $"{UiDir}/HallowTheme.tss";
            if (!File.Exists(themePath))
            {
                File.WriteAllText(themePath, "@import url(\"unity-theme://default\");\n");
                AssetDatabase.ImportAsset(themePath);
            }
            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(themePath);
            var panel = Asset<PanelSettings>($"{UiDir}/HallowPanel.asset");
            panel.themeStyleSheet = theme;
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1920, 1080);
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 0.5f;
            EditorUtility.SetDirty(panel);
            var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>($"{UiDir}/Hallow.uss");
            if (sheet == null) throw new Exception("Hallow.uss missing");
            return (panel, sheet);
        }

        static T AddUi<T>(string name, PanelSettings panel, StyleSheet sheet) where T : MonoBehaviour
        {
            var go = new GameObject(name);
            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            var c = go.AddComponent<T>();
            Ser.Edit(c, so => so.Ref("styleSheet", sheet));
            return c;
        }

        static void AddEventSystem()
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<InputSystemUIInputModule>();
        }

        // ------------------------------------------------------------------ scenes

        /// <summary>Fail the setup when a reference that the game needs ended up empty.</summary>
        static void Require(Object target, params string[] props)
        {
            if (target == null) throw new Exception("Require: target missing");
            var so = new SerializedObject(target);
            foreach (var p in props)
            {
                var prop = so.FindProperty(p) ?? throw new Exception($"{target.GetType().Name}.{p} not found");
                if (prop.objectReferenceValue == null) throw new Exception($"{target.name}/{target.GetType().Name}.{p} is empty");
            }
        }

        /// <summary>Fresh reference to an asset (by its path, or by its instance id if it is still loaded).</summary>
        static T Reload<T>(T asset) where T : Object
        {
            if (asset == null && ReferenceEquals(asset, null)) return null;
            string path = AssetDatabase.GetAssetPath(asset.GetEntityId());
            var fresh = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<T>(path);
            if (fresh == null) throw new Exception($"could not reload {typeof(T).Name} ({path})");
            return fresh;
        }

        static void BuildMenuScene(NetworkPrefabsList list, PanelSettings panel, StyleSheet sheet)
        {
            Directory.CreateDirectory(SceneDir);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // opening a scene unloads assets nothing references yet: load them again by path
            list = Reload(list);
            panel = Reload(panel);
            sheet = Reload(sheet);

            var camGo = new GameObject("MenuCamera");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.035f, 0.04f, 0.05f);
            camGo.transform.SetPositionAndRotation(new Vector3(0f, 1.5f, -4.2f), Quaternion.Euler(4f, 0f, 0f));
            camGo.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = true;
            camGo.AddComponent<AudioListener>();
            camGo.tag = "MainCamera";

            // the menu is the poster itself (MainMenuController + Hallow/MenuArt shader); no 3D backdrop
            cam.backgroundColor = Color.black;
            camGo.GetComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.08f, 0.08f, 0.1f);
            RenderSettings.fog = false;
            RenderSettings.skybox = null;
            var (art, artMat) = MenuArtAssets();

            var nmGo = new GameObject("NetworkManager");
            var nm = nmGo.AddComponent<NetworkManager>();
            var utp = nmGo.AddComponent<UnityTransport>();
            utp.SetConnectionData("127.0.0.1", ConnectionManager.Port, "0.0.0.0");
            utp.ConnectTimeoutMS = 1000;
            utp.MaxConnectAttempts = 10;
            if (nm.NetworkConfig == null) nm.NetworkConfig = new NetworkConfig();
            nm.NetworkConfig.NetworkTransport = utp;
            nm.NetworkConfig.EnableSceneManagement = true;
            nm.NetworkConfig.ConnectionApproval = true;
            nm.NetworkConfig.TickRate = 30;
            nm.NetworkConfig.PlayerPrefab = null;
            nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Clear();
            nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(list);
            nmGo.AddComponent<ConnectionManager>();

            var menu = AddUi<MainMenuController>("MainMenu", panel, sheet);
            Ser.Edit(menu, so =>
            {
                so.Ref("art", art);
                so.Ref("artMaterial", artMat);
            });
            AddEventSystem();
            NoBakedLighting("MenuLighting");
            Require(menu, "styleSheet", "art", "artMaterial");
            Require(Object.FindAnyObjectByType<UIDocument>(), "m_PanelSettings");
            if (nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Any(l => l == null)) throw new Exception("NetworkPrefabsList missing");
            EditorSceneManager.SaveScene(scene, MenuScenePath);
            Log("menu scene saved");
        }

        /// <summary>The user's menu poster, copied byte for byte into the project (the original in Asset/
        /// is never touched), imported uncompressed so it looks exactly the same, plus the shader material.</summary>
        static (Texture2D art, Material mat) MenuArtAssets()
        {
            const string source = "Asset/photo_2026-12-10_18-49-09.jpg";
            string dest = $"{UiDir}/MenuArt.jpg";
            // the user may tidy Asset/ away: the exact copy already in the project is then used as it is
            if (!File.Exists(source) && !File.Exists(dest)) throw new Exception("menu poster missing: " + source);
            if (!File.Exists(source)) Log($"menu poster: {source} not found, keeping the copy {dest}");
            else if (!File.Exists(dest) || !File.ReadAllBytes(dest).AsSpan().SequenceEqual(File.ReadAllBytes(source)))
            {
                File.Copy(source, dest, true);
                AssetDatabase.ImportAsset(dest, ImportAssetOptions.ForceUpdate);
            }
            var ti = (TextureImporter)AssetImporter.GetAtPath(dest);
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = true;
            ti.mipmapEnabled = false;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.filterMode = FilterMode.Bilinear;
            ti.maxTextureSize = 2048;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.alphaSource = TextureImporterAlphaSource.None;
            ti.SaveAndReimport();
            var art = AssetDatabase.LoadAssetAtPath<Texture2D>(dest);

            string matPath = $"{UiDir}/MenuArt.mat";
            var shader = Shader.Find("Hallow/MenuArt") ?? throw new Exception("Hallow/MenuArt shader not found");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            mat.shader = shader;
            mat.mainTexture = art;
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            Log($"menu art {art.width}x{art.height} {ti.textureCompression}");
            return (art, mat);
        }

        static void NoBakedLighting(string name)
        {
            string path = $"{SceneDir}/{name}.lighting";
            var ls = AssetDatabase.LoadAssetAtPath<LightingSettings>(path);
            if (ls == null)
            {
                ls = new LightingSettings { name = name };
                AssetDatabase.CreateAsset(ls, path);
            }
            ls.bakedGI = false;
            ls.realtimeGI = false;
            Lightmapping.lightingSettings = ls;
        }

        static void BuildCampusScene(GameConfig config, GameObject player, GameObject bot, GameObject gift, List<GameObject> zombies, Fx fx,
            PanelSettings panel, StyleSheet sheet)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // opening a scene unloads assets nothing references yet: load them again by path
            config = Reload(config);
            player = Reload(player);
            bot = Reload(bot);
            gift = Reload(gift);
            zombies = zombies.Select(Reload).ToList();
            panel = Reload(panel);
            sheet = Reload(sheet);
            fx = FxMaterials();
            var campus = CampusBlockoutBuilder.Build(config, gift);

            // bright late afternoon: a high warm sun, light ambient and thin haze, so everything reads clearly
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.9f, 0.78f);
            sun.intensity = 2.3f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.72f;
            sun.transform.rotation = Quaternion.Euler(40f, 128f, 0f);
            var sky = AssetDatabase.LoadAssetAtPath<Material>($"{EditorMaterials.Folder}/Sky.mat");
            if (sky == null)
            {
                sky = new Material(Shader.Find("Skybox/Procedural"));
                AssetDatabase.CreateAsset(sky, $"{EditorMaterials.Folder}/Sky.mat");
            }
            sky.SetFloat("_SunSize", 0.045f);
            sky.SetFloat("_SunSizeConvergence", 4f);
            sky.SetFloat("_AtmosphereThickness", 1.1f);
            sky.SetColor("_SkyTint", new Color(0.5f, 0.55f, 0.68f));
            sky.SetColor("_GroundColor", new Color(0.32f, 0.3f, 0.28f));
            sky.SetFloat("_Exposure", 1.3f);
            EditorUtility.SetDirty(sky);
            RenderSettings.skybox = sky;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.66f, 0.7f, 0.8f);
            RenderSettings.ambientEquatorColor = new Color(0.62f, 0.57f, 0.5f);
            RenderSettings.ambientGroundColor = new Color(0.34f, 0.31f, 0.27f);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 1f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.0055f;
            RenderSettings.fogColor = new Color(0.74f, 0.72f, 0.7f);
            NoBakedLighting("CampusLighting");

            var volumeGo = new GameObject("PostProcess");
            var volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = VolumeProfileAsset();

            // the defended building: its heart (the generator room) is built with its components by the builder
            var cb = campus.building.GetComponent<CampusBuilding>() ?? throw new Exception("CampusBuilding missing on the heart");

            // game systems
            var sys = new GameObject("GameSystems");
            sys.AddComponent<NetworkObject>();
            var waves = sys.AddComponent<WaveManager>();
            Ser.Edit(waves, so =>
            {
                so.Ref("config", config);
                so.Refs("spawnPoints", campus.zombieSpawns.Cast<Object>().ToList());
            });
            var gm = sys.AddComponent<GameManager>();
            Ser.Edit(gm, so =>
            {
                so.Ref("config", config);
                so.Ref("waves", waves);
                so.Ref("playerPrefab", player);
                so.Ref("botPrefab", bot);
                so.Refs("playerSpawns", campus.playerSpawns.Cast<Object>().ToList());
                so.Ref("building", cb);
            });

            var fxGo = new GameObject("Fx");
            fxGo.AddComponent<NetworkObject>();
            var fxm = fxGo.AddComponent<FxManager>();
            Ser.Edit(fxm, so =>
            {
                so.Ref("tracerMaterial", fx.tracer);
                so.Ref("turretTracerMaterial", fx.turretTracer);
                so.Ref("bloodMaterial", fx.blood);
                so.Ref("dustMaterial", fx.dust);
                so.Ref("acidMaterial", fx.acid);
                so.Ref("fireMaterial", fx.fire);
            });

            var poolGo = new GameObject("ZombiePool");
            var pool = poolGo.AddComponent<NetworkObjectPool>();
            Ser.Edit(pool, so =>
            {
                so.Refs("prefabs", zombies.Cast<Object>().ToList());
                so.Int("prewarmPerPrefab", 12);
            });

            var overview = new GameObject("OverviewCamera");
            var ocam = overview.AddComponent<Camera>();
            ocam.farClipPlane = 600f;
            overview.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = true;
            overview.AddComponent<AudioListener>();
            overview.AddComponent<OverviewCamera>();
            overview.transform.SetPositionAndRotation(new Vector3(30f, 28f, -45f), Quaternion.Euler(25f, -30f, 0f));

            AddUi<HudController>("HUD", panel, sheet);
            AddEventSystem();

            // navmesh from physics colliders of the static world
            var navGo = new GameObject("NavMesh");
            var surface = navGo.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.All;
            surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
            // glass walls are part of the walkable world; barriers (doors, windows) are sealed by carving obstacles
            surface.layerMask = Layers.Mask(0, Layers.Environment, Layers.Building, Layers.Glass);
            surface.BuildNavMesh();
            string navPath = $"{SceneDir}/Campus_NavMesh.asset";
            AssetDatabase.DeleteAsset(navPath);
            AssetDatabase.CreateAsset(surface.navMeshData, navPath);
            var tri = NavMesh.CalculateTriangulation();
            Log($"navmesh: {tri.vertices.Length} verts, {tri.indices.Length / 3} tris");

            Require(gm, "config", "waves", "playerPrefab", "botPrefab", "building");
            Require(waves, "config");
            Require(fxm, "tracerMaterial", "bloodMaterial", "fireMaterial", "acidMaterial");
            Require(Object.FindAnyObjectByType<HudController>(), "styleSheet");
            Require(Object.FindAnyObjectByType<UIDocument>(), "m_PanelSettings");
            Require(volume, "sharedProfile");
            Require(surface, "m_NavMeshData");
            Require(cb, "footprint", "glowOn", "glowOff");
            foreach (var b in campus.breaches) Require(b, "barrier", "obstacle", "brokenVisual", "point");
            foreach (var l in campus.locks) Require(l, "door", "obstacle", "point");
            foreach (var m in campus.mounts) Require(m, "turret", "point");
            foreach (var k in campus.racks) Require(k, "roomLock", "point");
            Require(campus.medBay, "roomLock", "glow");
            Require(campus.giftTree, "giftPrefab", "burst");
            Log($"university: {campus.breaches.Count} breaches, {campus.locks.Count} locks, {campus.mounts.Count} mounts, " +
                $"{campus.consoles.Count} consoles, {campus.racks.Count} racks");
            EditorSceneManager.SaveScene(scene, CampusScenePath);
            // in-scene network objects need their hash from the saved scene
            var validate = typeof(NetworkObject).GetMethod("OnValidate", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var no in Object.FindObjectsByType<NetworkObject>(FindObjectsInactive.Include))
            {
                validate?.Invoke(no, null);
                EditorUtility.SetDirty(no);
                Log($"scene network object {no.name} hash {no.PrefabIdHash}");
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, CampusScenePath);
            Log("campus scene saved");
        }

        /// <summary>Stronger ambient occlusion on the PC renderer so props sit on the ground.</summary>
        static void TuneRenderer()
        {
            var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>("Assets/Settings/PC_Renderer.asset");
            if (data == null) return;
            foreach (var f in data.rendererFeatures)
            {
                if (f == null || !f.GetType().Name.Contains("AmbientOcclusion")) continue;
                var so = new SerializedObject(f);
                void Num(string p, float v)
                {
                    var prop = so.FindProperty("m_Settings." + p);
                    if (prop != null) prop.floatValue = v;
                }
                Num("Intensity", 1f);
                Num("Radius", 0.45f);
                Num("DirectLightingStrength", 0.3f);
                var down = so.FindProperty("m_Settings.Downsample");
                if (down != null) down.boolValue = true; // half resolution: much cheaper on integrated GPUs
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(f);
            }
            // shadows: two cascades and medium soft shadows are plenty for a 110 m yard
            var rp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            if (rp != null)
            {
                rp.shadowCascadeCount = 2;
                // integrated GPUs are fill-rate bound at 1280x720 and up: draw 85 % and upscale with FSR
                rp.renderScale = 0.85f;
                rp.upscalingFilter = UpscalingFilterSelection.FSR;
                rp.shadowDistance = 45f;
                var rso = new SerializedObject(rp);
                var soft = rso.FindProperty("m_SoftShadowQuality");
                if (soft != null) soft.intValue = 2;
                rso.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(rp);
            }
        }

        static VolumeProfile VolumeProfileAsset()
        {
            string path = $"{Data}/CampusVolume.asset";
            AssetDatabase.DeleteAsset(path);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);
            var bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(1.15f);
            bloom.intensity.Override(0.8f);
            bloom.scatter.Override(0.75f);
            bloom.tint.Override(new Color(1f, 0.9f, 0.82f));
            var tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.ACES);
            var color = profile.Add<ColorAdjustments>(true);
            color.postExposure.Override(0.7f);
            color.contrast.Override(8f);
            color.saturation.Override(6f);
            var white = profile.Add<WhiteBalance>(true);
            white.temperature.Override(0f);
            white.tint.Override(0f);
            var vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.16f);
            vignette.smoothness.Override(0.42f);
            var grain = profile.Add<FilmGrain>(true);
            grain.type.Override(FilmGrainLookup.Medium1);
            grain.intensity.Override(0.06f);
            grain.response.Override(0.8f);
            var ca = profile.Add<ChromaticAberration>(true);
            ca.intensity.Override(0.04f);
            foreach (var c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }
    }
}
