// Editor-only derivative for small, fully settled poses. The original rig,
// active VAT clips, skin UVs and independent weapon assets stay untouched.
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Fenghuo.Game.Core;
using static UnityEngine.Mathf;

public static class RestPoseBaker
{
    const string Dir="Assets/Resources/Siege/";
    sealed class Cell {
        public Vector3 position;
        public int samples;
        public readonly List<int> splits=new();
    }
    // Read only the last frame. Assets are intentionally non-readable in players.
    internal static Color[] ReadPose(Texture2D atlas,int firstRow,int rows){
        var prev=RenderTexture.active;
        var temp=RenderTexture.GetTemporary(atlas.width,rows,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
        var pixels=new Texture2D(atlas.width,rows,TextureFormat.RGBAFloat,false,true);
        try{
            Graphics.Blit(atlas,temp,new Vector2(1,(float)rows/atlas.height),new Vector2(0,(float)firstRow/atlas.height));
            RenderTexture.active=temp;
            pixels.ReadPixels(new Rect(0,0,atlas.width,rows),0,0,false);
            return pixels.GetPixels();
        }finally{
            RenderTexture.active=prev;
            RenderTexture.ReleaseTemporary(temp);
            UnityEngine.Object.DestroyImmediate(pixels);
        }
    }
    // Each spatial cell shares a position across UV seams. Preserve different
    // surface normals, materials and UV islands to avoid exposed seams in armour.
    static Mesh Resample(Mesh src,Vector3[] pos,Vector3[] normal,float pitch,string name){
        var output=new Mesh{name=name};
        var texture=src.uv;
        var vertices=new List<Vector3>();var uvs=new List<Vector2>();var normals=new List<Vector3>();
        var splitCells=new List<Cell>();var weight=new List<int>();
        var sections=new List<int>[src.subMeshCount];
        for(int sub=0;sub<sections.Length;sub++){
            var bins=new Dictionary<Vector3Int,Cell>();
            var map=new Dictionary<int,int>();
            float step=pitch*(sub==0?1f:.65f);
            int Sample(int j){
                if(map.TryGetValue(j,out int cached))return cached;
                var key=Vector3Int.RoundToInt(pos[j]/step);
                if(!bins.TryGetValue(key,out var cell))bins.Add(key,cell=new Cell());
                cell.samples++;cell.position+=pos[j];
                foreach(int k in cell.splits){
                    if(Vector3.Dot(normal[j],normals[k].normalized)<.12f||
                       (texture[j]-uvs[k]/weight[k]).sqrMagnitude>.0025f)continue;
                    normals[k]+=normal[j];uvs[k]+=texture[j];weight[k]++;
                    return map[j]=k;
                }
                int id=vertices.Count;
                vertices.Add(default);uvs.Add(texture[j]);normals.Add(normal[j]);
                weight.Add(1);splitCells.Add(cell);cell.splits.Add(id);
                return map[j]=id;
            }
            var faces=src.GetTriangles(sub);
            var triangles=sections[sub]=new List<int>();
            for(int t=0;t<faces.Length;t+=3){
                int a=Sample(faces[t]),b=Sample(faces[t+1]),c=Sample(faces[t+2]);
                if(splitCells[a]==splitCells[b]||splitCells[b]==splitCells[c]||splitCells[c]==splitCells[a])continue;
                triangles.Add(a);triangles.Add(b);triangles.Add(c);
            }
            if(triangles.Count==0)throw new InvalidOperationException("Missing surface "+name+"/"+sub);
        }
        for(int j=0;j<vertices.Count;j++){
            var cell=splitCells[j];
            vertices[j]=cell.position/cell.samples;
            uvs[j]/=weight[j];normals[j]=normals[j].normalized;
        }
        output.SetVertices(vertices);output.SetUVs(0,uvs);output.SetNormals(normals);
        output.subMeshCount=sections.Length;
        for(int s=0;s<sections.Length;s++)output.SetTriangles(sections[s],s,false);
        output.RecalculateBounds();output.RecalculateTangents();
        MeshUtility.Optimize(output);
        return output;
    }
    [MenuItem("Fenghuo/从现役步兵烘焙远景倒地姿势")]
    public static void Bake(){
        if(NationalInfantry.Published){NationalArmyInstaller.RebuildAll();return;}
        var roster=ExternalModelCatalog.LoadDefault();
        for(int i=0;i<3;i++){
            BakeEntry(roster.GetVatInfantry(i),Dir,"RestPose"+i+"_");
        }
        AssetDatabase.SaveAssets();
    }
    internal static Mesh[] BakeEntry(ExternalModelCatalog.VatUnitEntry entry,string folder,string prefix){
            var result=new Mesh[3];
            bool packed=entry.normTex.format==TextureFormat.RG16;
            var mesh=entry.bakedBaseMesh;
            int width=entry.posTex.width,rows=RoundToInt(entry.vatMaterial.GetVector("_VatParams").z);
            int first=RoundToInt(entry.deathClip.x+entry.deathClip.y-1)*rows;
            var raw=ReadPose(entry.posTex,first,rows);
            var n=ReadPose(entry.normTex,first,rows);
            var pos=new Vector3[mesh.vertexCount];var normal=new Vector3[pos.Length];
            ArmyAtlas.Indices(mesh,width,rows,out var positions,out var normals,entry.normTex.width);
            var bounds=new Bounds();
            for(int v=0;v<pos.Length;v++){
                int j=positions[v],k=normals[v];
                pos[v]=new Vector3(raw[j].r,raw[j].g,raw[j].b);
                normal[v]=packed?ArmyNormals.Decode(n[k].r,n[k].g):new Vector3(n[k].r,n[k].g,n[k].b);
                if(v==0)bounds=new Bounds(pos[v],Vector3.zero);else bounds.Encapsulate(pos[v]);
            }
            if(!float.IsFinite(bounds.size.magnitude)||bounds.size.z<1||bounds.size.y>1.45f)
                throw new InvalidOperationException("Death clip invalid: "+bounds);
            for(int lod=0;lod<3;lod++){
                string name=prefix+lod;
                string signature=name+"_"+mesh.vertexCount;
                Mesh rest;
                if(lod==2){
                    // Close-ups keep the exact final positions, including every
                    // armour vertex and the independent weapon submesh.
                    rest=UnityEngine.Object.Instantiate(mesh);
                    rest.name=signature;
                    rest.vertices=pos;rest.normals=normal;
                    rest.RecalculateTangents();rest.RecalculateBounds();
                }else rest=Resample(mesh,pos,normal,lod==0?.048f:.081f,signature);
                var path=folder+name+".asset";
                if((rest.bounds.size-bounds.size).magnitude>.15f)throw new InvalidOperationException("Lost silhouette "+name);
                Debug.Log($"[RestPose] {name} {pos.Length} -> {rest.vertexCount} vertices / {rest.triangles.Length/3} triangles. Original {bounds}, rest {rest.bounds}.");
                var old=AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if(old){EditorUtility.CopySerialized(rest,old);EditorUtility.SetDirty(old);UnityEngine.Object.DestroyImmediate(rest);}
                else AssetDatabase.CreateAsset(rest,path);
                result[lod]=old?old:rest;
                // CreateAsset initially names the mesh after the file, omitting its
                // vertex signature. Restore the signature on the very first bake.
                result[lod].name=signature;
                EditorUtility.SetDirty(result[lod]);
            }
            return result;
    }
}
