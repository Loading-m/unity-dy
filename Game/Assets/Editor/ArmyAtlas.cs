using System;
using System.Collections.Generic;
using UnityEngine;

// A UV seam or a hard armour edge may split one position into several vertices.
// Keep every vertex, triangle, UV, tangent and clip. Only the texture addresses
// change. Match positions and already-encoded normals independently, with no
// tolerance and only after comparing every frame. This is editor-only work.
internal static class ArmyAtlas
{
    sealed class Track : IEqualityComparer<int>
    {
        readonly Color[] xyz;
        readonly byte[] normal;
        readonly int stride,frames;
        public Track(int step,int count,Color[] p,byte[] n){stride=step;frames=count;xyz=p;normal=n;}
        int Sample(int i){
            if(xyz!=null)return xyz[i].GetHashCode();
            return normal[i*2]|(normal[i*2+1]<<8);
        }
        public int GetHashCode(int i)=>unchecked(Sample(i)*397^Sample(i+stride*(frames/2)));
        public bool Equals(int i,int j){
            for(int f=0;f<frames;f++,i+=stride,j+=stride){
                if(xyz!=null){if(!xyz[i].Equals(xyz[j]))return false;}
                else if(Sample(i)!=Sample(j))return false;
            }
            return true;
        }
        public int[] Index(int size,out List<int> sources){
            var known=new Dictionary<int,int>(size,this);
            var indices=new int[size];
            sources=new List<int>(size);
            for(int i=0;i<size;i++){
                if(!known.TryGetValue(i,out int k)){
                    k=sources.Count;
                    sources.Add(i);known.Add(i,k);
                }
                indices[i]=k;
            }
            return indices;
        }
    }
    public static void Compact(Mesh mesh,int frames,ref int width,ref int rows,ref Color[] positions,ref byte[] normals,out int normalWidth){
        int stride=width*rows,verts=mesh.vertexCount;
        var p=new Track(stride,frames,positions,null).Index(verts,out var psrc);
        var n=new Track(stride,frames,null,normals).Index(verts,out var nsrc);
        // The two normalized UV pairs already carry independent horizontal
        // coordinates. Keep a common frame height for temporal interpolation,
        // but allow separate row widths. Each row is a multiple of 128 bytes.
        normalWidth=width;
        int limit=Math.Min(8192,SystemInfo.maxTextureSize)/frames;
        int best=10*stride;
        for(int r=1;r<=limit;r++){
            int X(int count,int alignment)=>alignment*((count+r*alignment-1)/(r*alignment));
            int px=X(psrc.Count,16),nx=X(nsrc.Count,64);
            int bytes=(8*px+2*nx)*r;
            if(bytes>=best||px>2048||nx>2048||px*r>stride||nx*r>stride)continue;
            best=bytes;width=px;normalWidth=nx;rows=r;
        }
        int page=width*rows,normalPage=normalWidth*rows;
        // Source lists are ordered by first occurrence, so sources[k] >= k.
        // Moving pages in ascending order never overwrites an unread sample.
        for(int f=0;f<frames;f++){
            int src=f*stride,dest=f*page,ndest=f*normalPage;
            for(int j=0;j<psrc.Count;j++)positions[dest+j]=positions[src+psrc[j]];
            for(int j=0;j<nsrc.Count;j++){
                int a=(src+nsrc[j])*2,b=(ndest+j)*2;
                normals[b]=normals[a];normals[b+1]=normals[a+1];
            }
            Array.Clear(positions,dest+psrc.Count,page-psrc.Count);
            Array.Clear(normals,(ndest+nsrc.Count)*2,(normalPage-nsrc.Count)*2);
        }
        Array.Resize(ref positions,page*frames);
        Array.Resize(ref normals,normalPage*frames*2);
        var addresses=new Vector4[verts];
        for(int j=0;j<verts;j++)
            addresses[j]=new Vector4((p[j]%width+.5f)/width,p[j]/width,(n[j]%normalWidth+.5f)/normalWidth,n[j]/normalWidth);
        mesh.SetUVs(1,addresses);
        Debug.Log($"[ArmyAtlas] {mesh.name} vertices={verts} positions={psrc.Count} normals={nsrc.Count} samples={stride}->{page}/{normalPage} frames={frames} saved={(10*stride-best)*frames/1048576.0:F2} MiB");
    }
    public static void Indices(Mesh mesh,int width,int rows,out int[] pos,out int[] nrm,int normalWidth=0){
        if(normalWidth==0)normalWidth=width;
        var uv=new List<Vector4>();
        mesh.GetUVs(1,uv);
        if(uv.Count!=mesh.vertexCount)throw new InvalidOperationException("Missing VAT addresses in "+mesh.name);
        bool split=mesh.GetVertexAttributeDimension(UnityEngine.Rendering.VertexAttribute.TexCoord1)==4;
        pos=new int[uv.Count];nrm=new int[uv.Count];
        int At(float u,float row,int columns){
            int x=Mathf.FloorToInt(u*columns),y=Mathf.RoundToInt(row);
            if((uint)x>=columns||(uint)y>=rows)throw new InvalidOperationException("Invalid VAT sample in "+mesh.name);
            return y*columns+x;
        }
        for(int i=0;i<uv.Count;i++){
            var v=uv[i];
            pos[i]=At(v.x,v.y,width);
            nrm[i]=split?At(v.z,v.w,normalWidth):pos[i];
        }
    }
}
