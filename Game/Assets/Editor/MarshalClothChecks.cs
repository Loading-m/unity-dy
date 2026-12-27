using System;
using Fenghuo.Game.Presentation;
using UnityEngine;

public static class MarshalClothChecks
{
    static void Require(bool ok,string issue){
        if(!ok)throw new InvalidOperationException("[MarshalCloth] "+issue);
    }

    static void Run(int cols,int rows,int iterations){
        int stride=cols+1;
        Vector3 collar=new Vector3(0,.51f,-.165f);
        // Two coarse quads at different depths. The rear plate must win even if the
        // front surface is submitted last and no source vertex lies near the center.
        Vector3[] body={
            new(-.33f,-.19f,-.28f),new(.33f,-.19f,-.28f),
            new(.33f,.56f,-.28f),new(-.33f,.56f,-.28f),
            new(-.33f,-.19f,.15f),new(.33f,-.19f,.15f),
            new(.33f,.56f,.15f),new(-.33f,.56f,.15f)
        };
        var solver=new MarshalClothSolver(cols,rows,.94f,1.34f,collar,body,
            new[]{0,1,2,2,3,0,4,6,5,6,4,7});
        Require(solver.SampledCells>150,"undersampled triangles");
        var vertices=solver.Vertices;
        var bind=(Vector3[])vertices.Clone();
        Require(vertices.Length==stride*(rows+1),"topology");
        Require(Mathf.Abs(bind[cols/2].z+.291f)<.0001f,"wrong back depth");
        var mount=Matrix4x4.Translate(new Vector3(0,1.8f,0));
        solver.Reset(mount);
        float peak=0,travel=0;
        var timings=new long[420];
        Vector3 pos=new Vector3(0,1.8f,0);
        for(int frame=0;frame<480;frame++){
            float t=frame/60f;
            float speed=t>=1&&t<6 ? 5f : 0;
            float yaw=180*Mathf.SmoothStep(0,1,Mathf.Clamp01(t-3));
            Quaternion turn=Quaternion.Euler(0,yaw,0);
            pos+=turn*Vector3.forward*(speed/60);
            pos.y=1.8f+.008f*speed*Mathf.Sin(6*Mathf.PI*t);
            mount=Matrix4x4.TRS(pos,turn,Vector3.one);
            long start=System.Diagnostics.Stopwatch.GetTimestamp();
            solver.Step(1f/60,mount,.18f,speed,0,false,iterations);
            if(frame>=60)timings[frame-60]=System.Diagnostics.Stopwatch.GetTimestamp()-start;
            peak=Mathf.Max(peak,solver.PeakStretch());
            int hem=rows*stride+cols/2;
            travel=Mathf.Max(travel,(vertices[hem]-bind[hem]).magnitude);
            for(int i=0;i<vertices.Length;i++){
                var p=vertices[i];
                Require(p.sqrMagnitude<16,"unstable particle");
                if(i<2*stride)Require(p==bind[i],"detached pin");
                else{
                    Require(p.y<=vertices[i-stride].y-.0019f,"inverted row");
                    if(i%stride!=0)Require(p.x>=vertices[i-1].x+.0029f,"inverted column");
                }
                if(Mathf.Abs(p.x)<.29f&&p.y>-.14f&&p.y<.52f)
                    Require(p.z<=-.2869f,"back penetration");
            }
        }
        Require(travel>.015f,"hem frozen");
        solver.Step(.016f,Matrix4x4.Translate(new Vector3(50,2,0)),.18f,0,0);
        Require((vertices[vertices.Length-1]-bind[bind.Length-1]).magnitude<.05f,"teleport");
        var prone=Matrix4x4.TRS(new Vector3(0,.19f,0),Quaternion.Euler(-90,0,0),Vector3.one);
        for(int i=0;i<80;i++)solver.Step(.016f,prone,0,0,0,true);
        for(int i=2*stride;i<vertices.Length;i++)
            Require(prone.MultiplyPoint3x4(vertices[i]).y>=.0059f,"floor");
        solver.Reset(Matrix4x4.identity);
        for(int i=0;i<vertices.Length;i++)Require(vertices[i]==bind[i],"state reset");
        Array.Sort(timings);
        double p95=1000.0*timings[398]/System.Diagnostics.Stopwatch.Frequency;
        Debug.Log($"[MarshalCloth] PASS {cols}x{rows} iterations={iterations} frames=480 cells={solver.SampledCells} peakStretch={peak:F3} hemTravel={travel:F3} stepP95ms={p95:F3}");
    }

    [UnityEditor.MenuItem("Fenghuo/验证礼物骑将披风")]
    public static void Verify(){
        Run(8,10,5);
        Run(10,14,5);
        Run(14,18,12);
        var fallback=new MarshalClothSolver(8,10,.94f,1.34f,new Vector3(0,.51f,-.165f),null,null);
        fallback.Step(.016f,Matrix4x4.Translate(Vector3.up*2),.18f,3,0);
        Require(fallback.SampledCells==0&&fallback.Vertices[98].sqrMagnitude<16,"fallback");
    }
}
