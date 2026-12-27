using System;
using System.Linq;
using Fenghuo.Game.Core;
using UnityEditor;
using UnityEngine;

// This authoring step is deliberately separate from the external humanoid importer.
// Keep the same grip and sweep as MountedLegion even if FBX axis conventions change.
public static class MarshalLance
{
    const string Dir = "Assets/Art/MarshalV01/";
    const string Source = Dir + "Lance.fbx";
    const string ColorMap = Dir + "Lance_BaseColor.png";
    const string MetalMap = Dir + "Lance_Metallic.png";
    const string MeshPath = Dir + "Zixiao.asset";
    const string MatPath = Dir + "Zixiao.mat";
    const string Config = "Assets/Resources/BattleSettings.asset";
    const string ShaderName = "Fenghuo/FactionPBR";
    const float Tip = 2.66f, Base = 1.72f, Heel = -1.18f;
    static void Check(bool ok, string why) {
        if (!ok) throw new InvalidOperationException("[MarshalLance] " + why);
    }

    static T Load<T>(string path) where T : UnityEngine.Object
    {
        var a = AssetDatabase.LoadAssetAtPath<T>(path);
        Check(a, "Missing " + path);
        return a;
    }

    static Texture2D Texture(string path, bool srgb)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        Check(ti, "Missing texture " + path);
        ti.textureType = TextureImporterType.Default;
        ti.sRGBTexture = srgb;
        ti.alphaSource = TextureImporterAlphaSource.FromInput;
        ti.alphaIsTransparency = false;
        // The palette atlas only has 16 regions. Prevent averaging other
        // materials into the gold tip at phone-size or oblique camera angles.
        ti.mipmapEnabled = false;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.SaveAndReimport();
        return Load<Texture2D>(path);
    }

    static void Geometry(Mesh mesh)
    {
        Check(mesh && mesh.isReadable && mesh.vertexCount > 0 && mesh.subMeshCount == 1, "Expected a readable single-submesh lance");
        Check(mesh.uv.Length == mesh.vertexCount && mesh.normals.Length == mesh.vertexCount &&
              mesh.tangents.Length == mesh.vertexCount, "PBR vertex data missing");
        Check(Mathf.Abs(mesh.bounds.max.z - Tip) < .002f &&
              Mathf.Abs(mesh.bounds.min.z - Heel) < .002f, "Grip, units or length changed: " + mesh.bounds);
        Check(mesh.vertices.Any(p => (p - Vector3.forward * Tip).sqrMagnitude < .000004f),
              "Weapon tip does not meet the sweep endpoint");
    }

    static Mesh Bake()
    {
        var importer = AssetImporter.GetAtPath(Source) as ModelImporter;
        Check(importer, "Missing " + Source);
        importer.isReadable = true;
        importer.animationType = ModelImporterAnimationType.None;
        importer.importAnimation = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.importNormals = ModelImporterNormals.Import;
        importer.importTangents = ModelImporterTangents.CalculateMikk;
        importer.meshCompression = ModelImporterMeshCompression.Off;
        importer.SaveAndReimport();

        var source = Load<GameObject>(Source);
        var filter = source.GetComponentsInChildren<MeshFilter>(true).Single();
        var nodes = source.GetComponentsInChildren<Transform>(true);
        var grip = filter.transform.position;
        Vector3 Offset(string name) => nodes.Single(t => t.name == name).position - grip;
        var tip = Offset("LanceTip");
        Check(Mathf.Abs(tip.magnitude - Tip) < .002f, "Expected tip at 2.66 m, got " + tip.magnitude);
        var aim = Quaternion.FromToRotation(tip, Vector3.forward);
        Check((aim * Offset("LanceBase") - Vector3.forward * Base).magnitude < .002f, "Blade base disagrees with sweep");
        var transform = Matrix4x4.Rotate(aim) * Matrix4x4.Translate(-grip) * filter.transform.localToWorldMatrix;
        var normal = transform.inverse.transpose;
        var src = filter.sharedMesh;
        var p = src.vertices;
        var n = src.normals;
        var indices = src.triangles;
        for (int i=0; i<p.Length; i++){
            p[i] = transform.MultiplyPoint3x4(p[i]);
            n[i] = normal.MultiplyVector(n[i]).normalized;
        }
        if (transform.determinant < 0) {
            for (int i=0; i<indices.Length; i+=3) {
                var tmp = indices[i];
                indices[i] = indices[i+1];
                indices[i+1] = tmp;
            }
        }
        var result = new Mesh { name="Zixiao", indexFormat=src.indexFormat, vertices=p,
            normals=n, uv=src.uv, triangles=indices };
        result.RecalculateBounds();
        result.RecalculateTangents();
        Geometry(result);
        return result;
    }

    [MenuItem("Fenghuo/武器/安装紫霄马枪样板")]
    public static void Install()
    {
        var settings = Load<BattleSettings>(Config);
        var shader = Shader.Find(ShaderName);
        Check(shader, "Missing shader " + ShaderName);
        var mesh = Bake();
        var albedo = Texture(ColorMap, true);
        var packed = Texture(MetalMap, false);
        var asset = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        if (asset) {
            EditorUtility.CopySerialized(mesh, asset);
            UnityEngine.Object.DestroyImmediate(mesh);
            EditorUtility.SetDirty(asset);
        } else {
            asset = mesh;
            AssetDatabase.CreateAsset(asset, MeshPath);
        }

        var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (!mat) {
            mat = new Material(shader) { name="Zixiao" };
            AssetDatabase.CreateAsset(mat, MatPath);
        }
        mat.shader = shader;
        mat.SetTexture("_MainTex", albedo);
        mat.SetTexture("_MetallicGlossMap", packed);
        mat.SetFloat("_HasMetallicMap", 1);
        // FactionPBR multiplies these channels by 2 and 1.5 respectively.
        mat.SetFloat("_Metallic", .5f);
        mat.SetFloat("_Glossiness", 2f/3f);
        mat.SetFloat("_UseVAT", 0);
        mat.SetFloat("_FactionTintStrength", 0);
        mat.SetColor("_Color", Color.white);
        EditorUtility.SetDirty(mat);
        settings.marshalLance = asset;
        settings.marshalLanceMaterial = mat;
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
        Verify();
    }

    [MenuItem("Fenghuo/武器/验证紫霄马枪样板")]
    public static void Verify()
    {
        var settings = Load<BattleSettings>(Config);
        var mesh = Load<Mesh>(MeshPath);
        var mat = Load<Material>(MatPath);
        Geometry(mesh);
        Check(mat.shader && mat.shader.name == ShaderName &&
              mat.GetFloat("_UseVAT") == 0 && mat.GetFloat("_FactionTintStrength") == 0 &&
              mat.GetFloat("_HasMetallicMap") == 1, "Unexpected shader, tint or animation");
        Check(mat.GetTexture("_MainTex") == Load<Texture2D>(ColorMap) &&
              mat.GetTexture("_MetallicGlossMap") == Load<Texture2D>(MetalMap) &&
              !((TextureImporter)AssetImporter.GetAtPath(MetalMap)).sRGBTexture &&
              ((TextureImporter)AssetImporter.GetAtPath(ColorMap)).sRGBTexture, "PBR map or color space mismatch");
        bool bound = settings.marshalLance == mesh && settings.marshalLanceMaterial == mat;
        if(!bound) Debug.LogWarning("[MarshalLance] Inspector override or disabled. Sample is not active.");
        Debug.Log($"[MarshalLance] PASS bound={bound} axis=+Z grip=0 base={Base} tip={Tip} triangles={mesh.GetIndexCount(0)/3}");
    }
}
