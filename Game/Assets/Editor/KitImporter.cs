using UnityEditor;
using UnityEngine;

static class KitImporter
{
    const string Folder = "Assets/Resources/Siege/";
    static Texture2D grain;
    static float Seamless(float x,float y,int frequency)
    {
        float u=x*frequency,v=y*frequency;
        return Mathf.Lerp(Mathf.Lerp(Mathf.PerlinNoise(u,v),Mathf.PerlinNoise(u-frequency,v),x),
                          Mathf.Lerp(Mathf.PerlinNoise(u,v-frequency),Mathf.PerlinNoise(u-frequency,v-frequency),x),y);
    }

    public static Material Surface(Color albedo,int mode)
    {
        var m=new Material(Shader.Find("Fenghuo/Patina")){color=albedo,enableInstancing=true};
        m.SetTexture("_Grain",grain);
        m.SetFloat("_Mode",mode);
        return m;
    }

    public static void Import()
    {
        // Persisted meshes (pennon, cart, ram) are authored assets.
        // Rebuilding terrain must never replace them or import any character kit.
        grain=AssetDatabase.LoadAssetAtPath<Texture2D>(Folder+"Grain.asset");
        if(!grain)CreateGrain();
        if(!AssetDatabase.LoadAssetAtPath<Material>(Folder+"RiderMetal.mat"))
            AssetDatabase.CreateAsset(Surface(Color.white,20),Folder+"RiderMetal.mat");
        BindEquipmentTextures();
    }

    public static void BindEquipmentTextures()
    {
        var mat=AssetDatabase.LoadAssetAtPath<Material>(Folder+"RiderMetal.mat");
        var silk=AssetDatabase.LoadAssetAtPath<Texture2D>(Folder+"Brocade.png");
        if(!mat||!silk)throw new System.InvalidOperationException("Missing banner and cloak material or brocade");
        if(mat.GetTexture("_Silk")==silk)return;
        mat.SetTexture("_Silk",silk);
        EditorUtility.SetDirty(mat);
    }

    static void CreateGrain()
    {
        const int size=512;
        grain=new Texture2D(size,size,TextureFormat.RGBA32,true,true){wrapMode=TextureWrapMode.Repeat};
        var pixels=new Color32[size*size];
        var random=new System.Random(2026);
        for(int j=0;j<pixels.Length;j++){
            float x=(j%size)/(float)size,y=(j/size)/(float)size;
            pixels[j]=new Color(Seamless(x,y,8),.63f*Seamless(x,y,33)+.37f*Seamless(x,y,111),(float)random.NextDouble());
        }
        grain.SetPixels32(pixels);
        grain.Apply(true,true);
        AssetDatabase.CreateAsset(grain,Folder+"Grain.asset");
    }
}
