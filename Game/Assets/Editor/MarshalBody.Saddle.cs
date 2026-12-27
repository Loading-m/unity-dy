using System;
using System.Linq;
using UnityEngine;
using Fenghuo.Game.Presentation;
using static UnityEngine.Mathf;

public static partial class MarshalBody
{
    // Compare the actual clothed saddle underside to the top of the horse's
    // saddle in a central 12 x 14 cm patch. Measure in horse space so the same
    // diagnostic holds at all Inspector scales. Never use rider bounds or props.
    static void MeasureSaddle(MountedWarhorseRig horse,MountedBodyRig rider,Measure d)
    {
        const int width=13,height=15;
        const float step=.01f;
        var saddle=horse.saddle;
        var lower=Enumerable.Repeat(float.NegativeInfinity,width*height).ToArray();
        var upper=Enumerable.Repeat(float.PositiveInfinity,width*height).ToArray();
        void Cast(Component subject, bool human)
        {
            foreach(var skin in subject.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh=skin.sharedMesh;
                var p=mesh.vertices;
                var w=mesh.boneWeights;
                var bones=skin.bones;
                var local=horse.barrel.worldToLocalMatrix;
                var bonesToHorse=mesh.bindposes.Select((bind,i)=>local*bones[i].localToWorldMatrix*bind).ToArray();
                for(int i=0;i<p.Length;i++)
                {
                    var v=p[i];var a=w[i];
                    p[i]=bonesToHorse[a.boneIndex0].MultiplyPoint3x4(v)*a.weight0+
                         bonesToHorse[a.boneIndex1].MultiplyPoint3x4(v)*a.weight1+
                         bonesToHorse[a.boneIndex2].MultiplyPoint3x4(v)*a.weight2+
                         bonesToHorse[a.boneIndex3].MultiplyPoint3x4(v)*a.weight3-saddle;
                }
                var tris=mesh.triangles;
                for(int k=0;k<tris.Length;k+=3)
                {
                    var a=p[tris[k]];var b=p[tris[k+1]];var c=p[tris[k+2]];
                    if(a.y>.34f&&b.y>.34f&&c.y>.34f||a.y<-.24f&&b.y<-.24f&&c.y<-.24f)continue;
                    int x0=Max(-6,CeilToInt(Min(a.x,Min(b.x,c.x))/step));
                    int x1=Min(6,FloorToInt(Max(a.x,Max(b.x,c.x))/step));
                    int z0=Max(-7,CeilToInt(Min(a.z,Min(b.z,c.z))/step));
                    int z1=Min(7,FloorToInt(Max(a.z,Max(b.z,c.z))/step));
                    if(x1<x0||z1<z0)continue;
                    var ab=b-a;var ac=c-a;
                    var det=ab.x*ac.z-ab.z*ac.x;
                    if(Abs(det)<1e-10f)continue;
                    for(int x=x0;x<=x1;x++)for(int z=z0;z<=z1;z++)
                    {
                        float dx=x*step-a.x, dz=z*step-a.z;
                        float u=(dx*ac.z-dz*ac.x)/det, v=(dz*ab.x-dx*ab.z)/det;
                        if(u<0||v<0||u+v>1)continue;
                        float y=a.y+u*ab.y+v*ac.y;
                        if(y<-.24f||y>.34f)continue;
                        int index=x+6+(z+7)*width;
                        if(human)upper[index]=Min(upper[index],y);
                        else lower[index]=Max(lower[index],y);
                    }
                }
            }
        }
        Cast(horse,false);Cast(rider,true);
        var gap=Enumerable.Range(0,lower.Length).Select(i=>upper[i]-lower[i]).Where(float.IsFinite).OrderBy(v=>v).ToArray();
        Check(gap.Length>=80,"Insufficient saddle overlap for measured contact");
        d.seatGapP10=gap[gap.Length/10];d.seatGapP50=gap[gap.Length/2];d.seatGapP90=gap[gap.Length*9/10];
        Debug.Log($"[Saddle] {d.country} {rider.name} clothed median={d.seatGapP50:F4} cover={gap.Length}/195");
    }
}
