using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;

namespace Hallow.EditorTools
{
    /// <summary>anim_meta.json written by Tools/blender/anim_lib.py next to each character FBX.</summary>
    public class AnimMeta
    {
        public class Clip
        {
            public string name;
            public float seconds;
            public bool loop;
            public float groundSpeed;
            public readonly Dictionary<string, float> events = new();
        }

        public readonly Dictionary<string, Clip> clips = new();
        public float height = 1.8f;

        static readonly Regex ClipRx = new(
            "\"(\\w+)\":\\s*\\{\\s*\"seconds\":\\s*([\\d.eE+-]+),\\s*\"loop\":\\s*(true|false),\\s*\"events\":\\s*\\{([^}]*)\\},\\s*\"groundSpeed\":\\s*([\\d.eE+-]+)");
        static readonly Regex EventRx = new("\"(\\w+)\":\\s*([\\d.eE+-]+)");
        static readonly Regex HeightRx = new("\"height\":\\s*([\\d.eE+-]+)");

        static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        public static AnimMeta Load(string folder)
        {
            string path = Path.Combine(folder, "anim_meta.json");
            if (!File.Exists(path)) return null;
            string json = File.ReadAllText(path);
            var meta = new AnimMeta();
            foreach (Match m in ClipRx.Matches(json))
            {
                var c = new Clip
                {
                    name = m.Groups[1].Value,
                    seconds = F(m.Groups[2].Value),
                    loop = m.Groups[3].Value == "true",
                    groundSpeed = F(m.Groups[5].Value),
                };
                foreach (Match e in EventRx.Matches(m.Groups[4].Value)) c.events[e.Groups[1].Value] = F(e.Groups[2].Value);
                meta.clips[c.name] = c;
            }
            var h = HeightRx.Match(json);
            if (h.Success) meta.height = F(h.Groups[1].Value);
            return meta;
        }

        public Clip Get(string name) => clips.TryGetValue(name, out var c) ? c : null;
    }

    /// <summary>Import settings for the character FBX files: Generic rig with its own
    /// avatar, readable bone hierarchy, clips named after the Blender actions.</summary>
    public class CharacterImportPostprocessor : AssetPostprocessor
    {
        public const string Root = "Assets/Hallow/Art/Characters/";

        public override uint GetVersion() => 4;

        bool IsCharacter => assetPath.StartsWith(Root, StringComparison.Ordinal) &&
                            assetPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);

        void OnPreprocessModel()
        {
            if (!IsCharacter) return;
            var mi = (ModelImporter)assetImporter;
            mi.useFileScale = true;
            mi.globalScale = 1f;
            mi.importCameras = false;
            mi.importLights = false;
            mi.importBlendShapes = false;
            mi.importConstraints = false;
            mi.isReadable = false;
            mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.skinWeights = ModelImporterSkinWeights.Standard;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
            mi.animationType = ModelImporterAnimationType.Generic;
            mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            mi.optimizeGameObjects = false;
            mi.importAnimation = true;
            mi.animationCompression = ModelImporterAnimationCompression.Optimal;
            mi.resampleCurves = true;
        }

        void OnPreprocessAnimation()
        {
            if (!IsCharacter) return;
            var mi = (ModelImporter)assetImporter;
            var meta = AnimMeta.Load(Path.GetDirectoryName(assetPath));
            var clips = mi.defaultClipAnimations;
            foreach (var c in clips)
            {
                string name = c.name;
                int bar = name.LastIndexOf('|');
                if (bar >= 0) name = name.Substring(bar + 1);
                c.name = name;
                var info = meta?.Get(name);
                bool loop = info?.loop ?? (name.StartsWith("Idle") || name.StartsWith("Walk") || name.StartsWith("Run") ||
                                           name.StartsWith("Strafe") || name == "Build");
                c.loopTime = loop;
                c.loopPose = false;
                c.keepOriginalOrientation = true;
                c.keepOriginalPositionY = true;
                c.keepOriginalPositionXZ = true;
            }
            mi.clipAnimations = clips;
        }
    }
}
