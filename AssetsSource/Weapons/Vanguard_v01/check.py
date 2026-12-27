"""Validate independent FBXs, metrics, textures, mesh topology, connected trims and grip/tip axes."""
import bpy as B, bmesh, json, math, hashlib
from pathlib import Path
from mathutils import Vector as V
from mathutils.bvhtree import BVHTree
P=Path(__file__).resolve().parent
def sha(f):return hashlib.sha256(f.read_bytes()).hexdigest()
report=dict(tool='Blender '+B.app.version_string,units='m',up='+Y',forward='+Z',objects={},textures={})
for index,name in enumerate(('Saber','Shield','Pike')):
    B.ops.wm.read_factory_settings(use_empty=True)
    f=P/(name+'.fbx')
    B.ops.import_scene.fbx(filepath=str(f))
    o=B.data.objects[name]
    assert len(B.data.objects)==1
    assert o.type=='MESH' and o.location.length<1e-5 and all(abs(s-1)<1e-5 for s in o.scale)
    m=o.data
    assert m.uv_layers.active and len(m.materials)==1
    assert all(math.isfinite(u) and .001<u<.999 for l in m.uv_layers.active.data for u in l.uv)
    for t in ['Albedo','Metallic']:
        path=P/(t+'.png')
        im=B.data.images.load(str(path))
        assert im.size[:]==(512,512)
        report['textures'][t]=sha(path)
    b=bmesh.new();b.from_mesh(m)
    assert all(e.is_manifold and e.is_contiguous for e in b.edges)
    assert all(f.calc_area()>1e-12 for f in b.faces)
    b.free()
    assert all(t.area>1e-13 for t in m.loop_triangles)
    G=[set() for v in m.vertices]
    for e in m.edges:
        a,c=e.vertices;G[a].add(c);G[c].add(a)
    pts=[]
    for v in m.vertices:
        p=o.matrix_world@v.co
        pts.append(V((p.x,p.z,-p.y)))
    def distance(v):return min((q-V(v)).length for q in pts)
    if name in ['Saber','Pike']:
        z,base=(1.056,.189) if name=='Saber' else (2.23,1.713)
        assert distance((0,0,z))<.00026 and distance((0,0,base))<.026
        assert abs(max(p.z for p in pts)-z)<1e-6
        assert distance((0,0,0))<.026
        if name=='Pike':
            assert abs(min(p.z for p in pts)+.95)<1e-6
            assert distance((0,0,.445))<.023
    else:
        assert distance((0,0,0))<.02
        assert abs(max(math.hypot(p.x,p.y) for p in pts)-.364)<1e-6
        assert max(p.z for p in pts)<.21 and min(p.z for p in pts)>-.023
    classified=set();pieces=[]
    for j in range(len(G)):
        if j in classified:continue
        todo=[j];ids=set()
        while todo:
            k=todo.pop()
            if k in classified:continue
            ids.add(k);classified.add(k);todo.extend(G[k])
        faces=[list(f.vertices) for f in m.polygons if f.vertices[0] in ids]
        pieces.append((ids,BVHTree.FromPolygons(pts,faces)))
    groups=[]
    visited=set()
    for j in range(len(pieces)):
        if j in visited:continue
        ids={j};todo=[j]
        while todo:
            k=todo.pop()
            for h,(indices,tree) in enumerate(pieces):
                if h in ids or h in visited:continue
                if tree.overlap(pieces[k][1]):ids.add(h);todo.append(h)
        visited.update(ids)
        groups.append(ids)
    print(name,len(pieces),len(groups),len(m.loop_triangles))
    for ids in groups[1:]:
        print('   group', sorted(ids),pts[min(pieces[min(ids)][0])])
    report['objects'][name]=dict(vertices=len(m.vertices),triangles=len(m.loop_triangles),closed_shells=len(pieces),contact_islands=len(groups),fbx=sha(f))
assert [k['contact_islands'] for k in report['objects'].values()]==[1,1,1], 'Detached decorative part'
(P/'checks.json').write_text(json.dumps(report,indent=2)+'\n')
