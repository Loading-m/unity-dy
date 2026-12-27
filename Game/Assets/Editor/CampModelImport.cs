using System;
using UnityEditor;
using UnityEngine;

// Only the approved, already fitted Studio exports live in this folder.
// The original mesh, UVs, custom normals and PBR image files remain intact.
internal sealed class CampModelImport : AssetPostprocessor
{
    internal const string Folder="Assets/Art/FieldCamps/";
    bool IsCamp=>assetPath.StartsWith(Folder+"Camp",StringComparison.Ordinal);
    void OnPreprocessModel(){
        if(!IsCamp)return;
        var fbx=(ModelImporter)assetImporter;
        fbx.animationType=ModelImporterAnimationType.None;
        fbx.importAnimation=fbx.importCameras=fbx.importLights=fbx.addCollider=false;
        fbx.materialImportMode=ModelImporterMaterialImportMode.None;
        fbx.meshCompression=ModelImporterMeshCompression.Off;
        fbx.importNormals=ModelImporterNormals.Import;
        fbx.importTangents=ModelImporterTangents.CalculateMikk;
        fbx.isReadable=true;
        fbx.useFileScale=true;
        fbx.bakeAxisConversion=true;
        fbx.globalScale=1;
        fbx.weldVertices=false;
        fbx.optimizeMeshPolygons=fbx.optimizeMeshVertices=false;
    }
    void OnPreprocessTexture(){
        if(!IsCamp)return;
        bool normal=assetPath.EndsWith("_Normal.png",StringComparison.Ordinal);
        bool packed=assetPath.EndsWith("_MetallicSmoothness.png",StringComparison.Ordinal);
        if(!normal&&!packed&&!assetPath.EndsWith("_Albedo.png",StringComparison.Ordinal))return;
        var tex=(TextureImporter)assetImporter;
        tex.textureType=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
        tex.sRGBTexture=!normal&&!packed;
        tex.alphaSource=packed?TextureImporterAlphaSource.FromInput:TextureImporterAlphaSource.None;
        tex.alphaIsTransparency=false;
        tex.flipGreenChannel=false;
        tex.mipmapEnabled=true;tex.anisoLevel=6;tex.filterMode=FilterMode.Trilinear;
        tex.wrapMode=TextureWrapMode.Clamp;tex.maxTextureSize=4096;
        tex.textureCompression=TextureImporterCompression.CompressedHQ;
        var pc=tex.GetPlatformTextureSettings("Standalone");
        pc.overridden=true;pc.maxTextureSize=4096;
        pc.format=normal?TextureImporterFormat.BC5:TextureImporterFormat.BC7;
        tex.SetPlatformTextureSettings(pc);
    }
}
