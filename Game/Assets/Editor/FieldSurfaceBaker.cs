using System;
using UnityEngine;
using UnityEditor;
using static UnityEngine.Mathf;

// One baked, wrapping 12 m height field. RGB stores the surface slopes and dry
// albedo so that distant noise, the tread edges and the pebbles can mip together.
public static class FieldSurfaceBaker
{
    const int N = 1024, M = N-1;
    const string Path = "Assets/Maps/EarthGrain.asset";
    static int Index(int i,int j) => (i & M) + N*(j & M);
    static float Hash(int x,int y,int mask) {
        unchecked{
            uint a = (uint)(x & mask)*2739339251u ^ (uint)(y & mask)*1871467759u;
            a ^= a >> 16; a *= 2246822519u; a ^= a >> 13;
            return (a & 65535)/65535f;
        }
    }
    static float Lattice(float x,float y,int cycles) {
        x*=cycles;y*=cycles;
        int a=FloorToInt(x),b=FloorToInt(y);
        float u=x-a,v=y-b;
        u=u*u*(3-2*u);v=v*v*(3-2*v);
        int k=cycles-1;
        return Lerp(Lerp(Hash(a,b,k),Hash(a+1,b,k),u),Lerp(Hash(a,b+1,k),Hash(a+1,b+1,k),u),v);
    }
    public static Texture2D Soil()
    {
        var map=new Texture2D(N,N,TextureFormat.RGBA32,true,true) {
            name="EarthGrain",wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear,anisoLevel=4
        };
        var rng=new System.Random(82349);
        float V(float a,float b)=>Lerp(a,b,(float)rng.NextDouble());
        var h = new float[N*N];
        var colour = new float[N*N];
        var grit = new float[N*N];
        for(int y=0;y<N;y++)for(int x=0;x<N;x++){
            int i=Index(x,y);
            float a=x/(float)N,b=y/(float)N;
            float large=.53f*Lattice(a,b,4)+.31f*Lattice(a,b,8)+.16f*Lattice(a,b,16);
            a+=(Lattice(a,b,8)-.5f)*.043f;b+=(Lattice(a,b,16)-.5f)*.02f;
            float dirt=.47f*Lattice(a,b,32)+.29f*Lattice(a,b,64)+.24f*Lattice(a,b,128);
            float sand=.31f*Lattice(a,b,128)+.26f*Lattice(a,b,256)+.21f*Lattice(a,b,512)+V(0,.22f);
            h[i]=1.97f*large+.89f*dirt+.51f*sand;
            colour[i]=.45f*large+.31f*dirt+.34f*sand;
            grit[i]=Clamp01(.76f*large+.4f*Lattice(a-.1f,b+.1f,8));
        }
        // Seed stones in drifts; thin gravel in the compressed patches.
        for(int k=0;k<28960;k++){
            int x0=rng.Next(N),y0=rng.Next(N);
            if(grit[Index(x0,y0)]<V(.28f,.73f))continue;
            float r=V(.9f,2.06f)+Pow(V(0,1),10)*4.9f;
            float a=V(0,6.28f),u=Cos(a),v=Sin(a),ratio=V(1,2.11f);
            float light=V(-.17f,.22f),bump=V(.15f,.61f);
            int extent=CeilToInt(r);
            for(int y=-extent;y<=extent;y++)for(int x=-extent;x<=extent;x++){
                float dx=x*u+y*v,dy=(y*u-x*v)*ratio;
                float d=(dx*dx+dy*dy)/(r*r);
                if(d>=1)continue;
                int i=Index(x+x0,y+y0);
                h[i]+=bump*(1-d);
                colour[i]+=light-.16f*d*d;
            }
        }
        // Scuffed pairs of heels and occasional broken horseshoe impressions.
        for(int k=0;k<82;k++){
            float a=V(-3.14f,3.14f),u=Cos(a),v=Sin(a);
            float X=V(0,N),Y=V(0,N);
            bool horse=k%5==0;
            for(int j=0;j<5;j++){
                float side=(j%2==0?-1:1)*V(7,14);
                int x0=RoundToInt(X+v*side),y0=RoundToInt(Y-u*side);
                float depth=V(.18f,.54f);
                for(int y=-15;y<=15;y++)for(int x=-15;x<=15;x++){
                    float dx=(x*u+y*v)*.083f,dy=(y*u-x*v)*.20f;
                    int i=Index(x+x0,y+y0);
                    float d=dx*dx+dy*dy+Hash(x+x0,y+y0,M)*.124f;
                    if(horse){
                        d=dx*dx*3.28f+dy*dy*.91f;
                        if(dx<-.32f)continue;
                        d=Abs(d-.88f)*2.22f;
                    }else if(dx<-.32f&&dx>-.46f)continue;
                    if(d>1.25f)continue;
                    float v1=depth*((1-Clamp01(d))-.33f*Clamp01(1-Abs(d-1)*4));
                    h[i]-=v1;
                    colour[i]-=.33f*v1;
                }
                X+=u*49+V(-3,3);Y+=v*49+V(-4,4);
            }
        }
        var packed=new Color32[N*N];
        for(int j=0;j<N;j++)for(int i=0;i<N;i++){
            int k=Index(i,j);
            float x=h[Index(i-1,j)]-h[Index(i+1,j)];
            float y=h[Index(i,j-1)]-h[Index(i,j+1)];
            float pit=h[k]-.25f*(h[Index(i+1,j)]+h[Index(i-1,j)]+h[Index(i,j+1)]+h[Index(i,j-1)]);
            packed[k]=new Color(.5f+x*.68f,.5f+y*.68f,colour[k]+pit*.34f,grit[k]);
        }
        map.SetPixels32(packed);map.Apply(true,true);
        var existing=AssetDatabase.LoadAssetAtPath<Texture2D>(Path);
        if(!existing){AssetDatabase.CreateAsset(map,Path);return map;}
        EditorUtility.CopySerialized(map,existing);
        EditorUtility.SetDirty(existing);
        UnityEngine.Object.DestroyImmediate(map);
        return existing;
    }
}
