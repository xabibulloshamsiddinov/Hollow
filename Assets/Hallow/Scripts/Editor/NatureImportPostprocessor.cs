using System;
using UnityEditor;

namespace Hallow.EditorTools
{
    /// <summary>Import settings for the user's Nature models (Tools/blender/build_nature.py output):
    /// static meshes in metres with the axis conversion baked in; the trees keep their wind shape keys.
    /// Materials are remapped to project materials by <see cref="NatureAssets"/>.</summary>
    public class NatureImportPostprocessor : AssetPostprocessor
    {
        public const string Root = "Assets/Hallow/Art/Nature/";

        public override uint GetVersion() => 3;

        bool IsNature => assetPath.StartsWith(Root, StringComparison.Ordinal) &&
                         assetPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);

        void OnPreprocessModel()
        {
            if (!IsNature) return;
            var mi = (ModelImporter)assetImporter;
            mi.useFileScale = true;
            mi.globalScale = 1f;
            mi.bakeAxisConversion = true;
            mi.importCameras = false;
            mi.importLights = false;
            mi.importVisibility = false;
            mi.importConstraints = false;
            mi.importBlendShapes = assetPath.Contains("/Trees/");
            mi.importBlendShapeNormals = ModelImporterNormals.None;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.CalculateMikk;
            mi.isReadable = false;
            mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.indexFormat = ModelImporterIndexFormat.Auto;
            mi.addCollider = false;
            mi.generateSecondaryUV = false;
            // the trees' wind is a legacy clip on their blend shapes: rig "None" would drop the skinned renderer
            mi.animationType = assetPath.Contains("/Trees/") ? ModelImporterAnimationType.Legacy : ModelImporterAnimationType.None;
            mi.importAnimation = false;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
        }
    }
}
