using UnityEngine;
using Settings = Fenghuo.Game.Core.BattleSettings;

namespace Fenghuo.Game.Presentation
{
    // One dynamic mesh per gift marshal. Woven body and metallic edging share
    // the existing Patina atlas and a single draw. Never apply flag wind twice.
    sealed class MarshalCloak
    {
        const int Columns=10, Rows=14, Stride=Columns+1;
        const int BodyCount=Stride*(Rows+1), Edges=2*Rows+Columns;
        internal static readonly Vector3 Collar=new(0,.51f,-.165f);
        readonly MarshalClothSolver cloth;
        readonly Mesh mesh;
        readonly MaterialPropertyBlock properties=new();
        readonly Vector3[] points=new Vector3[BodyCount+2*(Edges+1)];
        static readonly int Team=Shader.PropertyToID("_Team");
        bool dirty=true;

        internal static MarshalClothSolver Bind(Mesh body)
        {
            bool sample=body && body.isReadable;
            var prototype=new MarshalClothSolver(Columns,Rows,.94f,1.34f,Collar,
                sample?body.vertices:null,sample?body.triangles:null);
            Debug.Log($"[MarshalCloth] body={(body?body.name:"socket")} sampled={prototype.SampledCells} nodes={BodyCount}");
            return prototype;
        }

        internal MarshalCloak(MarshalClothSolver prototype)
        {
            cloth=new MarshalClothSolver(prototype);
            mesh=new Mesh{name="MarshalCloak",hideFlags=HideFlags.DontSave};
            mesh.MarkDynamic();
            var colors=new Color32[points.Length];
            var atlas=new Vector3[points.Length];
            var tris=new int[6*(Rows*Columns+Edges)];
            int n=0;
            void Quad(int a,int b,int c,int d){
                tris[n++]=a;tris[n++]=b;tris[n++]=c;
                tris[n++]=a;tris[n++]=c;tris[n++]=d;
            }
            for(int y=0;y<=Rows;y++)for(int x=0;x<=Columns;x++){
                int i=y*Stride+x;
                // Patina uses alpha 1 for faction dye and UV.z 2 for Brocade.
                colors[i]=new Color32(255,255,255,1);
                atlas[i]=new Vector3(.007f+.486f*x/Columns,.007f+.486f*y/Rows,2);
                if(x<Columns&&y<Rows)Quad(i,i+1,i+Stride+1,i+Stride);
            }
            for(int e=0;e<=Edges;e++){
                int i=BodyCount+2*e;
                colors[i]=new Color32(174,93,27,2);
                colors[i+1]=new Color32(255,214,111,2);
                if(e<Edges)Quad(i,i+2,i+3,i+1);
            }
            UpdateMesh();
            mesh.colors32=colors;
            mesh.SetUVs(0,atlas);
            mesh.triangles=tris;
            mesh.RecalculateNormals();
        }

        void UpdateMesh()
        {
            System.Array.Copy(cloth.Vertices,points,BodyCount);
            // Separate seam vertices keep the metallic material ID out of the silk.
            // Extrude a continuous ribbon around both sides and the trailing hem.
            for(int e=0;e<=Edges;e++){
                int j=e<Rows?e*Stride:e<=Rows+Columns?Rows*Stride+e-Rows:(Edges-e)*Stride+Columns;
                Vector3 edge=points[j],outward=Vector3.zero;
                if(e<=Rows)outward+=(edge-points[j+1]).normalized;
                if(e>=Rows+Columns)outward+=(edge-points[j-1]).normalized;
                if(e>=Rows&&e<=Rows+Columns)outward+=(edge-points[j-Stride]).normalized;
                points[BodyCount+2*e]=edge;
                points[BodyCount+2*e+1]=edge+.022f*outward;
            }
            mesh.vertices=points;
        }

        internal void Draw(Matrix4x4 pose,float dt,float speed,float ground,int faction,Material material,bool fallen=false,float departure=0)
        {
            var settings=Settings.Current;
            if(dirty){cloth.Reset(pose);dirty=false;}
            if(dt>0){
                cloth.Step(dt,pose,settings.cloakWind,speed,ground,fallen,settings.cloakIterations);
                UpdateMesh();
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
            }
            properties.SetColor(Team,settings.Team(faction));
            properties.SetFloat("_Withdraw",departure);
            Graphics.DrawMesh(mesh,pose,material,0,null,0,properties);
        }

        internal void Dispose(){if(mesh)Object.Destroy(mesh);}
    }
}
