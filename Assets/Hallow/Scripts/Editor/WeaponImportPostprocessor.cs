using System;
using UnityEditor;

namespace Hallow.EditorTools
{
    /// <summary>Import settings for the user's weapon models (Tools/blender/build_weapons.py output):
    /// static meshes in metres, barrel along +Z, origin at the grip. Materials are remapped to project
    /// materials by <see cref="WeaponAssets"/>.</summary>
    public class WeaponImportPostprocessor : AssetPostprocessor
    {
        public const string Root = "Assets/Hallow/Art/Weapons/";

        public override uint GetVersion() => 1;

        bool IsWeapon => assetPath.StartsWith(Root, StringComparison.Ordinal) &&
                         assetPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);

        void OnPreprocessModel()
        {
            if (!IsWeapon) return;
            var mi = (ModelImporter)assetImporter;
            mi.useFileScale = true;
            mi.globalScale = 1f;
            mi.bakeAxisConversion = true;
            mi.importCameras = false;
            mi.importLights = false;
            mi.importVisibility = false;
            mi.importConstraints = false;
            mi.importBlendShapes = false;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.CalculateMikk;
            mi.isReadable = false;
            mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.addCollider = false;
            mi.generateSecondaryUV = false;
            mi.animationType = ModelImporterAnimationType.None;
            mi.importAnimation = false;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
        }
    }
}
