using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Fenghuo.Editor
{
    // Re-cut only the textile. Retain the authored shaft, finial, origin and asset GUID.
    public static class PennonBuilder
    {
        const string Path = "Assets/Resources/Siege/Pennon.asset";
        const int Steps = 22;
        const float Reach = 2.08f;
        const float HalfHoist = .73f;

        [MenuItem("Fenghuo/军旗/重制三角旗面")]
        public static void Build()
        {
            var target = AssetDatabase.LoadAssetAtPath<Mesh>(Path);
            if (!target || !target.isReadable || target.subMeshCount != 1)
                throw new System.InvalidOperationException("找不到可编辑的军旗原件");
            var raw = target.vertices;
            var normals = target.normals;
            var colors = target.colors32;
            var originalUV = target.uv;
            var triangles = target.triangles;
            var points = new List<Vector3>();
            var ns = new List<Vector3>();
            var tints = new List<Color32>();
            var uv = new List<Vector2>();
            var faces = new List<int>();
            var mapping = new int[raw.Length];
            int fabric = 0;
            for (int i = 0; i < raw.Length; ++i)
            {
                // The Patina material stores the surface index in the alpha byte.
                if (colors[i].a == 1) { fabric++; mapping[i] = -1; continue; }
                if (colors[i].a == 3 && originalUV.Length == raw.Length && originalUV[i].x < 0)
                { mapping[i] = -1; continue; } // generated ferrules
                mapping[i] = points.Count;
                points.Add(raw[i]); ns.Add(normals[i]); tints.Add(colors[i]); uv.Add(Vector2.zero);
            }
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = mapping[triangles[i]], b = mapping[triangles[i+1]], c = mapping[triangles[i+2]];
                if (a < 0 && b < 0 && c < 0) continue;
                if (a < 0 || b < 0 || c < 0)
                    throw new System.InvalidOperationException("旗杆与布面拓扑相连，需检查原件");
                faces.Add(a); faces.Add(b); faces.Add(c);
            }
            if (fabric == 0 || faces.Count == 0 || points.Count < 3)
                throw new System.InvalidOperationException("军旗必须同时包含旗杆与布面");

            // A triangular lattice collapses to ONE tip, without pinched quads, alpha
            // clipping or a rectangular shadow. The first column sits in the shaft.
            var silk = new Color32(20,165,157,1);
            for (int col = 0; col <= Steps; ++col)
            {
                int rows = Steps-col;
                int first = points.Count;
                float u = (float)col / Steps;
                for (int row = 0; row <= rows; ++row)
                {
                    float w = (float)(2*row-rows) / Steps;
                    points.Add(new Vector3(0,1.614f+.132f*u+HalfHoist*w,-.025f-Reach*u));
                    ns.Add(Vector3.left);
                    tints.Add(silk);
                    uv.Add(new Vector2(u,w));
                }
                for (int row = 0; row < rows; ++row)
                {
                    int a = first+row;
                    int b = a+rows+1;
                    faces.Add(a); faces.Add(a+1); faces.Add(b);
                    if (row+1 == rows) continue;
                    faces.Add(a+1); faces.Add(b+1); faces.Add(b);
                }
            }
            // Small rolled collars bind the two corners to the existing shaft.
            // Negative U marks only these removable parts for the next rebake.
            void Collar(float center)
            {
                const int sides=12;
                var band=new Color32(186,126,58,3);
                for (int ring=0; ring<4; ring++)
                {
                    bool end=ring==0 || ring==3;
                    float radius=end?.035f:.052f;
                    float y=center+(ring<2?-1:1)*(end?.044f:.032f);
                    float slope=ring==0?-.68f:ring==3?.68f:0;
                    int first=points.Count;
                    for (int j=0;j<sides;j++)
                    {
                        float a=2*Mathf.PI*j/sides;
                        float x=Mathf.Cos(a), z=Mathf.Sin(a);
                        points.Add(new Vector3(radius*x,y,radius*z));
                        ns.Add(new Vector3(x,slope,z).normalized);
                        tints.Add(band);uv.Add(Vector2.left);
                        if (ring==0) continue;
                        int p=first+j, q=first+(j+1)%sides;
                        faces.Add(p-sides);faces.Add(p);faces.Add(q);
                        faces.Add(p-sides);faces.Add(q);faces.Add(q-sides);
                    }
                }
            }
            Collar(.899f); Collar(2.314f);
            var mesh = new Mesh { name = target.name };
            try
            {
                mesh.SetVertices(points); mesh.SetNormals(ns);
                mesh.SetColors(tints); mesh.SetUVs(0,uv); mesh.SetTriangles(faces,0);
                var bounds = mesh.bounds;
                bounds.Expand(new Vector3(.55f,.18f,.18f)); // room for a moving tip
                mesh.bounds = bounds;
                EditorUtility.CopySerialized(mesh,target);
                EditorUtility.SetDirty(target);
                AssetDatabase.SaveAssetIfDirty(target);
                Debug.Log($"[Pennon] {points.Count} vertices, {faces.Count / 3} triangles, {AssetDatabase.AssetPathToGUID(Path)}");
            }
            finally { Object.DestroyImmediate(mesh); }
        }
    }
}
