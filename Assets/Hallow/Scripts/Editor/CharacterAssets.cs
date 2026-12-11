using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Hallow.EditorTools
{
    /// <summary>Character FBX helpers: clip lookup, material extraction, Animator Controllers.</summary>
    public static class CharacterAssets
    {
        public static string Folder(string name) => CharacterImportPostprocessor.Root + name;
        public static string Fbx(string name) => $"{Folder(name)}/{name}.fbx";
        public static GameObject Model(string name) => AssetDatabase.LoadAssetAtPath<GameObject>(Fbx(name));
        public static AnimMeta Meta(string name) => AnimMeta.Load(Folder(name));

        public static Dictionary<string, AnimationClip> Clips(string name)
        {
            var d = new Dictionary<string, AnimationClip>();
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(Fbx(name)))
                if (o is AnimationClip c && !c.name.StartsWith("__preview__"))
                    d[c.name] = c;
            return d;
        }

        /// <summary>Move the FBX's embedded materials into editable .mat files (once) and
        /// make sure normal maps are imported as normal maps.</summary>
        public static void PrepareMaterials(string name)
        {
            string fbx = Fbx(name);
            string dir = $"{Folder(name)}/Materials";
            var embedded = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Material>().ToList();
            if (embedded.Count > 0)
            {
                Directory.CreateDirectory(dir);
                var used = new HashSet<string>();
                foreach (var m in embedded)
                {
                    string safe = string.Join("_", m.name.Split(Path.GetInvalidFileNameChars()));
                    string n = safe;
                    for (int i = 2; !used.Add(n); i++) n = $"{safe}_{i}";
                    string err = AssetDatabase.ExtractAsset(m, $"{dir}/{n}.mat");
                    if (!string.IsNullOrEmpty(err)) Debug.LogWarning($"[HallowSetup] extract {m.name}: {err}");
                }
                AssetDatabase.WriteImportSettingsIfDirty(fbx);
                AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceUpdate);
            }
            if (!Directory.Exists(dir)) return;
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { dir }))
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (mat == null || !mat.HasProperty("_BumpMap")) continue;
                var tex = mat.GetTexture("_BumpMap");
                if (tex == null) continue;
                if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(tex)) is TextureImporter ti &&
                    ti.textureType != TextureImporterType.NormalMap)
                {
                    ti.textureType = TextureImporterType.NormalMap;
                    ti.SaveAndReimport();
                }
            }
        }

        public static IEnumerable<Material> Materials(string name)
        {
            string dir = $"{Folder(name)}/Materials";
            if (!Directory.Exists(dir)) yield break;
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { dir }))
                yield return AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
        }

        // ------------------------------------------------------------------ animators

        static AnimatorController NewController(string name)
        {
            string path = $"{Folder(name)}/{name}.controller";
            AssetDatabase.DeleteAsset(path);
            return AnimatorController.CreateAnimatorControllerAtPath(path);
        }

        static void Param(AnimatorController c, string name, AnimatorControllerParameterType type, float def = 0f)
        {
            c.AddParameter(new AnimatorControllerParameter { name = name, type = type, defaultFloat = def });
        }

        static AnimatorStateTransition Go(AnimatorState from, AnimatorState to, float duration, bool exitTime = false,
            float exitAt = 0.9f)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = exitTime;
            t.exitTime = exitAt;
            t.duration = duration;
            t.hasFixedDuration = true;
            return t;
        }

        static AnimatorStateTransition Any(AnimatorStateMachine sm, AnimatorState to, float duration)
        {
            var t = sm.AddAnyStateTransition(to);
            t.hasExitTime = false;
            t.duration = duration;
            t.hasFixedDuration = true;
            t.canTransitionToSelf = false;
            return t;
        }

        static AnimationClip Pick(Dictionary<string, AnimationClip> clips, params string[] names)
        {
            foreach (var n in names)
                if (clips.TryGetValue(n, out var c)) return c;
            return null;
        }

        /// <summary>Zombie: Idle/Walk locomotion, Attack/Hit/Special/Roar one-shots, Death.</summary>
        public static AnimatorController ZombieController(string name)
        {
            var clips = Clips(name);
            var c = NewController(name);
            Param(c, "Speed", AnimatorControllerParameterType.Float);
            Param(c, "AnimSpeed", AnimatorControllerParameterType.Float, 1f);
            Param(c, "Dead", AnimatorControllerParameterType.Bool);
            foreach (var trig in new[] { "Attack", "Hit", "Special", "Roar" }) Param(c, trig, AnimatorControllerParameterType.Trigger);

            var sm = c.layers[0].stateMachine;
            var idle = sm.AddState("Idle", new Vector3(300, 0));
            idle.motion = Pick(clips, "IdleMocap", "Idle");
            var walk = sm.AddState("Walk", new Vector3(300, 120));
            walk.motion = Pick(clips, "Walk");
            walk.speedParameter = "AnimSpeed";
            walk.speedParameterActive = true;
            sm.defaultState = idle;
            Go(idle, walk, 0.2f).AddCondition(AnimatorConditionMode.Greater, 0.15f, "Speed");
            Go(walk, idle, 0.25f).AddCondition(AnimatorConditionMode.Less, 0.1f, "Speed");

            var death = sm.AddState("Death", new Vector3(600, -80));
            death.motion = Pick(clips, "Death");
            Any(sm, death, 0.15f).AddCondition(AnimatorConditionMode.If, 0f, "Dead");
            Go(death, idle, 0f).AddCondition(AnimatorConditionMode.IfNot, 0f, "Dead");

            void Action(string state, string trigger, AnimationClip clip, float y)
            {
                if (clip == null) return;
                var s = sm.AddState(state, new Vector3(600, y));
                s.motion = clip;
                var t = Any(sm, s, 0.1f);
                t.AddCondition(AnimatorConditionMode.If, 0f, trigger);
                t.AddCondition(AnimatorConditionMode.IfNot, 0f, "Dead");
                Go(s, idle, 0.15f, true, 0.92f);
            }
            Action("Attack", "Attack", Pick(clips, "Attack"), 20);
            Action("Hit", "Hit", Pick(clips, "Hit"), 100);
            Action("Special", "Special", Pick(clips, "Spit", "Slam"), 180);
            Action("Roar", "Roar", Pick(clips, "Roar"), 260);
            EditorUtility.SetDirty(c);
            return c;
        }

        /// <summary>Player: 2D directional run blend, Build loop, Death.</summary>
        public static AnimatorController PlayerController(string name)
        {
            var clips = Clips(name);
            var c = NewController(name);
            Param(c, "MoveX", AnimatorControllerParameterType.Float);
            Param(c, "MoveY", AnimatorControllerParameterType.Float);
            Param(c, "AnimSpeed", AnimatorControllerParameterType.Float, 1f);
            Param(c, "Build", AnimatorControllerParameterType.Bool);
            Param(c, "Dead", AnimatorControllerParameterType.Bool);

            var loco = c.CreateBlendTreeInController("Locomotion", out var tree, 0);
            tree.blendType = BlendTreeType.FreeformDirectional2D;
            tree.blendParameter = "MoveX";
            tree.blendParameterY = "MoveY";
            tree.AddChild(Pick(clips, "Idle"), Vector2.zero);
            tree.AddChild(Pick(clips, "RunForward"), new Vector2(0f, 1f));
            tree.AddChild(Pick(clips, "RunBackward"), new Vector2(0f, -1f));
            tree.AddChild(Pick(clips, "StrafeLeft"), new Vector2(-1f, 0f));
            tree.AddChild(Pick(clips, "StrafeRight"), new Vector2(1f, 0f));
            loco.speedParameter = "AnimSpeed";
            loco.speedParameterActive = true;

            var sm = c.layers[0].stateMachine;
            sm.defaultState = loco;
            var build = sm.AddState("Build", new Vector3(500, 0));
            build.motion = Pick(clips, "Build");
            Go(loco, build, 0.15f).AddCondition(AnimatorConditionMode.If, 0f, "Build");
            Go(build, loco, 0.2f).AddCondition(AnimatorConditionMode.IfNot, 0f, "Build");

            var death = sm.AddState("Death", new Vector3(500, 120));
            death.motion = Pick(clips, "Death");
            Any(sm, death, 0.15f).AddCondition(AnimatorConditionMode.If, 0f, "Dead");
            Go(death, loco, 0.2f).AddCondition(AnimatorConditionMode.IfNot, 0f, "Dead");
            EditorUtility.SetDirty(c);
            return c;
        }
    }
}
