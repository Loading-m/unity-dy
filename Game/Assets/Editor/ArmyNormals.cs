using System;
using UnityEngine;
using static UnityEngine.Mathf;

// RG16 is two unsigned 8-bit channels in a linear, unfiltered texture. Each frame
// is decoded in the vertex shader before temporal interpolation. Position, IK,
// release and contact traces retain their original precision.
internal static class ArmyNormals
{
    static byte Channel(float x)=>(byte)Clamp(RoundToInt(x*127.5f+127.5f),0,255);
    public static void Encode(Vector3 n,byte[] dst,int offset){
        float sum=Abs(n.x)+Abs(n.y)+Abs(n.z);
        if(!(sum>1e-7f))throw new InvalidOperationException("Invalid skinned vertex normal.");
        float x=n.x/sum,y=n.y/sum;
        if(n.z<0){
            float old=x;
            x=(1-Abs(y))*Sign(x);
            y=(1-Abs(old))*Sign(y);
        }
        dst[offset]=Channel(x);dst[offset+1]=Channel(y);
    }
    public static Vector3 Decode(float r,float g){
        float x=2*r-1,y=2*g-1,z=1-Abs(x)-Abs(y);
        float k=Clamp01(-z);
        return new Vector3(x-k*Sign(x),y-k*Sign(y),z).normalized;
    }
    public static Texture2D Atlas(byte[] bytes,int w,int h){
        if(!SystemInfo.SupportsTextureFormat(TextureFormat.RG16))
            throw new InvalidOperationException("This platform lacks RG16 data textures.");
        var tex=new Texture2D(w,h,TextureFormat.RG16,false,true){name="Normals",
            filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,anisoLevel=0};
        tex.LoadRawTextureData(bytes);
        tex.Apply(false,true);
        return tex;
    }
    public static void Verify(){
        var bytes=new byte[2];float peak=0;
        for(int i=0;i<256;i++)for(int j=0;j<256;j++){
            float z=-1+2*i/255f,r=Sqrt(Max(0,1-z*z)),t=j*PI/128;
            var n=new Vector3(r*Cos(t),r*Sin(t),z);
            Encode(n,bytes,0);
            var actual=Decode(bytes[0]/255f,bytes[1]/255f);
            peak=Max(peak,Vector3.Angle(n,actual));
        }
        if(!float.IsFinite(peak)||peak>=1)throw new InvalidOperationException("Normal precision failure.");
        Debug.Log($"[NationalArmy] Normal packing: peak {peak:F4} degrees over 65536 samples");
    }
}
