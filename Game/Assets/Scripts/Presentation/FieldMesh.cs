using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fenghuo.Game.Presentation
{
    // World-space quads batched into one draw per blend mode, shared by both cameras.
    sealed class FieldMesh
    {
        readonly Mesh mesh;
        readonly Material material;
        readonly List<Vector3> positions=new(20000);
        readonly List<Vector4> uvs=new(20000);
        readonly List<Color32> colors=new(20000);
        readonly List<int> indices=new(30000);

        public FieldMesh(bool additive)
        {
            mesh=new Mesh{name=additive?"Light trails":"Battle dust",indexFormat=IndexFormat.UInt32};
            mesh.MarkDynamic();
            material=new Material(Resources.Load<Shader>("Siege/Radiance"));
            material.SetFloat("_Blend",additive?1:10);
            material.renderQueue=additive?3010:3000;
        }

        public void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color tint,int style=0,float noiseSeed=0)
        {
            int k=positions.Count;
            positions.Add(a); positions.Add(b); positions.Add(c); positions.Add(d);
            uvs.Add(new Vector4(-1,-1,style,noiseSeed)); uvs.Add(new Vector4(1,-1,style,noiseSeed));
            uvs.Add(new Vector4(1,1,style,noiseSeed)); uvs.Add(new Vector4(-1,1,style,noiseSeed));
            indices.Add(k); indices.Add(k+1); indices.Add(k+2);
            indices.Add(k); indices.Add(k+2); indices.Add(k+3);
            Color32 col=tint;
            for(int i=0;i<4;i++) colors.Add(col);
        }

        public void Facet(Vector3 a,Vector3 b,Vector3 c,Color tint){
            int k=positions.Count;
            positions.Add(a);positions.Add(b);positions.Add(c);
            indices.Add(k);indices.Add(k+1);indices.Add(k+2);
            Color32 col=tint;
            for(int i=0;i<3;i++){uvs.Add(Vector4.zero);colors.Add(col);}
        }

        public void Glow(Vector3 p,float r,Color color)
        {
            Vector3 x=Vector3.right*r,y=new Vector3(0,.84f,.54f)*r;
            Quad(p-x-y,p+x-y,p+x+y,p-x+y,color,1);
        }

        public void Footprint(Vector3 p,float w,float d,float alpha)
        {
            Vector3 x=Vector3.right*w,y=Vector3.forward*d;
            Quad(p-x-y,p+x-y,p+x+y,p-x+y,new Color(.052f,.019f,.014f,alpha),2);
        }

        public void Line(Vector3 a,Vector3 b,float width,Color tint,float taper=1)
        {
            var n=Vector3.Cross(b-a,new Vector3(.19f,.52f,-.84f)).normalized*(width*.5f);
            Quad(a-n,a+n,b+n*taper,b-n*taper,tint);
        }

        public static Vector3 Radial(float t) => new Vector3(Mathf.Cos(t),0,Mathf.Sin(t));
        public void Ring(Vector3 p,float r,float w,Color color,float sweep=6.283185f,float start=0)
        {
            int steps=Mathf.Max(6,Mathf.CeilToInt(sweep*11));
            Vector3 a=Radial(start);
            for(int i=1;i<=steps;i++){
                Vector3 b=Radial(start+sweep*i/steps);
                Quad(p+a*r,p+b*r,p+b*(r+w),p+a*(r+w),color);
                a=b;
            }
        }

        public void Draw()
        {
            mesh.Clear();
            if(indices.Count==0) return;
            mesh.SetVertices(positions); mesh.SetUVs(0,uvs); mesh.SetColors(colors);
            mesh.SetTriangles(indices,0);
            Graphics.DrawMesh(mesh,Matrix4x4.identity,material,0,null,0,null,ShadowCastingMode.Off,false);
            positions.Clear();uvs.Clear();colors.Clear();indices.Clear();
        }
        public void Dispose(){Object.Destroy(mesh);Object.Destroy(material);}
    }
}
