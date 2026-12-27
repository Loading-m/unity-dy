// Unity adaptation of bakboem/nb3-cloth-physics, 1f180d58fd48798047f96094b0d8f1277be93fb8.
// MIT, Copyright (c) 2026 senk-io. Full notice in Tools/ClothLab/vendor/nb3/LICENSE.
using System;
using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Fenghuo.Game.Presentation
{
    // Local X across shoulders, Y up, -Z behind the rider. The bind mesh excludes weapons.
    public sealed class MarshalClothSolver
    {
        const int W=24,H=36;
        readonly float[] back;
        readonly int stride;
        readonly float width,height;
        readonly Vector3 collar;
        readonly Vector3[] rest,prev;
        readonly float[] mass;
        public readonly Vector3[] Vertices;
        public int SampledCells {get;private set;}
        struct Link { public int a,b; public float length,share; }
        readonly Link[] links;
        Matrix4x4 last;
        float time;
        bool initialized,wasDown;

        public MarshalClothSolver(int cols,int rows,float width,float height,Vector3 collar,
                                  Vector3[] bodyVertices,int[] bodyTriangles)
        {
            if(cols<2 || rows<3 || cols>96 || rows>96 || !(width>0 && height>0))
                throw new ArgumentException("Invalid cloak dimensions");
            stride=cols+1;this.width=width;this.height=height;this.collar=collar;
            back=new float[W*H];
            Rasterize(bodyVertices,bodyTriangles);
            int n=stride*(rows+1);
            Vertices=new Vector3[n];rest=new Vector3[n];prev=new Vector3[n];mass=new float[n];
            var springs=new List<Link>(n*6);
            void Join(int a,int b){
                float sum=mass[a]+mass[b];
                if(sum>0)springs.Add(new Link{a=a,b=b,length=(rest[a]-rest[b]).magnitude,share=mass[a]/sum});
            }
            for(int r=0;r<=rows;r++){
                float v=(float)r/rows;
                for(int c=0;c<=cols;c++){
                    int i=r*stride+c;
                    float u=2f*c/cols-1;
                    var p=collar+new Vector3(.5f*width*u*(.54f+.46f*v),
                        -height*(.62f*v-.16f*v*v),-height*(.49f*v+.35f*v*v));
                    p.z+=.045f*u*u-.022f*Cos(u*PI*2.5f)*v;
                    p.z=Min(p.z,Surface(p)-.011f);
                    rest[i]=Vertices[i]=prev[i]=p;
                    mass[i]=r<2 ? 0 : .35f+.65f*v;
                    if(c>0)Join(i,i-1);
                    if(r>0)Join(i,i-stride);
                    if(c>0 && r>0)Join(i,i-stride-1);
                    if(c<cols && r>0)Join(i,i-stride+1);
                    if(c>1)Join(i,i-2);
                    if(r>1)Join(i,i-stride*2);
                }
            }
            links=springs.ToArray();
        }

        // All geometry-derived data is immutable after construction. A rider owns only
        // the moving particles, time and transform history, even when its template moves.
        internal MarshalClothSolver(MarshalClothSolver prototype){
            stride=prototype.stride;width=prototype.width;height=prototype.height;collar=prototype.collar;
            back=prototype.back;SampledCells=prototype.SampledCells;
            mass=prototype.mass;links=prototype.links;rest=prototype.rest;
            Vertices=(Vector3[])rest.Clone();
            prev=(Vector3[])rest.Clone();
        }

        Vector3 ToGrid(Vector3 p)=>new Vector3(((p.x-collar.x)/width+.5f)*(W-1),
            ((collar.y-p.y)/height+.05f)*(H-1),p.z);

        // Rear-most triangle depth wins, including triangles bridging sparse vertices.
        void Rasterize(Vector3[] vertices,int[] indices){
            for(int i=0;i<back.Length;i++)back[i]=float.PositiveInfinity;
            if(vertices==null || indices==null)return;
            var points=new Vector3[vertices.Length];
            for(int i=0;i<points.Length;i++)points[i]=ToGrid(vertices[i]);
            for(int i=0;i+2<indices.Length;i+=3){
                Vector3 a=points[indices[i]],b=points[indices[i+1]],c=points[indices[i+2]];
                Vector3 ab=b-a,ac=c-a;
                float det=ab.x*ac.y-ab.y*ac.x;
                if(Abs(det)<.000001f)continue;
                int left=Max(0,CeilToInt(Min(a.x,Min(b.x,c.x))));
                int right=Min(W-1,FloorToInt(Max(a.x,Max(b.x,c.x))));
                int first=Max(0,CeilToInt(Min(a.y,Min(b.y,c.y))));
                int bottom=Min(H-1,FloorToInt(Max(a.y,Max(b.y,c.y))));
                for(int y=first;y<=bottom;y++)for(int x=left;x<=right;x++){
                    float u=((x-a.x)*ac.y-(y-a.y)*ac.x)/det;
                    float v=((y-a.y)*ab.x-(x-a.x)*ab.y)/det;
                    if(u<-.00001f || v<-.00001f || u+v>1.00001f)continue;
                    int k=y*W+x;
                    float z=a.z+u*ab.z+v*ac.z;
                    if(z>=back[k])continue;
                    if(float.IsInfinity(back[k]))SampledCells++;
                    back[k]=z;
                }
            }
            var raw=(float[])back.Clone();
            for(int y=0;y<H;y++)for(int x=0;x<W;x++){
                int k=y*W+x;
                if(!float.IsInfinity(raw[k]))continue;
                for(int j=Max(0,y-1);j<=Min(H-1,y+1);j++)
                    for(int h=Max(0,x-1);h<=Min(W-1,x+1);h++)back[k]=Min(back[k],raw[j*W+h]);
            }
        }

        float Surface(Vector3 p){
            Vector3 grid=ToGrid(p);
            int x=RoundToInt(grid.x),y=RoundToInt(grid.y);
            if(x>=0&&x<W&&y>=0&&y<H){
                float z=back[y*W+x];
                if(!float.IsInfinity(z))return z;
            }
            // Without a bind mesh retain a rounded backstop over the torso only.
            return SampledCells==0 && Abs(p.x-collar.x)<.33f*width &&
                p.y>collar.y-.5f*height ? collar.z+.18f*(p.x-collar.x)*(p.x-collar.x) : float.PositiveInfinity;
        }

        public void Reset(Matrix4x4 localToWorld){
            Array.Copy(rest,Vertices,rest.Length);Array.Copy(rest,prev,rest.Length);
            last=localToWorld;initialized=true;time=0;wasDown=false;
        }

        public void Step(float dt,Matrix4x4 localToWorld,float wind,float speed,float groundY,
                         bool fallen=false,int iterations=5){
            Vector3 shift=(Vector3)localToWorld.GetColumn(3)-(Vector3)last.GetColumn(3);
            if(!initialized || shift.sqrMagnitude>9 || dt>.25f || wasDown!=fallen) Reset(localToWorld);
            wasDown=fallen;
            if(dt<=0)return;
            // Work relative to the translating mount. Retain yaw, pitch, roll and saddle bounce.
            last.m03=localToWorld.m03;last.m23=localToWorld.m23;
            Matrix4x4 inv=localToWorld.inverse;
            var relative=inv*last;
            last=localToWorld;
            float delta=Min(dt,.067f);
            int steps=Clamp(CeilToInt(delta*60-.001f),1,4);
            float h=delta/steps;
            Vector3 down=inv.MultiplyVector(Vector3.down);
            for(int i=2*stride;i<Vertices.Length;i++){
                Vertices[i]=relative.MultiplyPoint3x4(Vertices[i]);
                prev[i]=relative.MultiplyPoint3x4(prev[i]);
            }
            float gust=Clamp(wind,0,2)*2+Clamp(speed,0,12)*1.6f;
            for(int k=0;k<steps;k++){
                time+=h;
                for(int i=2*stride;i<Vertices.Length;i++){
                    Vector3 p=Vertices[i];
                    Vector3 velocity=Vector3.ClampMagnitude((p-prev[i])*Pow(.915f,h*60),3.2f*h);
                    prev[i]=p;
                    float wave=Sin(time*5.1f+i%stride*.65f+i/stride*.45f);
                    Vector3 force=down*7.5f+new Vector3(.17f*wave,.12f*wave,-.85f-.22f*wave)*gust;
                    force*=mass[i];
                    if(!fallen)force+=(rest[i]-p)*15;
                    Vertices[i]=p+velocity+force*(h*h);
                }
                for(int j=0;j<Clamp(iterations,1,16);j++){
                    foreach(var l in links){
                        Vector3 d=Vertices[l.b]-Vertices[l.a];
                        float len=d.magnitude;
                        if(len<.000001f)continue;
                        Vector3 correction=d*((len-l.length)*.75f/len);
                        Vertices[l.a]+=correction*l.share;
                        Vertices[l.b]-=correction*(1-l.share);
                    }
                    for(int i=2*stride;i<Vertices.Length;i++){
                        Vector3 p=Vertices[i];
                        if(!fallen){
                            if(i%stride!=0)p.x=Max(p.x,Vertices[i-1].x+.003f);
                            // Approximate the upper saddle and rump in rider coordinates.
                            float aft=(collar.z-p.z)/height;
                            if(aft>0 && aft<.9f && Abs(p.x-collar.x)<width*.405f){
                                float rump=collar.y-height*(.31f+.30f*aft);
                                p.y=Max(p.y,rump);
                            }
                            p.y=Min(p.y,Vertices[i-stride].y-.002f);
                        }
                        p.z=Min(p.z,Surface(p)-.007f);
                        float gap=localToWorld.m10*p.x+localToWorld.m11*p.y+localToWorld.m12*p.z+
                                  localToWorld.m13-groundY-.006f;
                        if(gap<0)p+=down*gap;
                        Vertices[i]=p;
                    }
                }
            }
        }

        public float PeakStretch(){
            float ratio=0;
            foreach(var link in links)
                ratio=Max(ratio,(Vertices[link.a]-Vertices[link.b]).magnitude/Max(.000001f,link.length));
            return ratio;
        }
    }
}
