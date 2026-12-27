import bpy as B, bmesh, json, math, hashlib
from pathlib import Path
from mathutils import Vector
P=Path(__file__).resolve().parent
B.ops.wm.read_factory_settings(use_empty=True)
B.ops.import_scene.fbx(filepath=str(P/'Lance.fbx'))
L=B.data.objects['Lance']
m=L.data
coords=[L.matrix_world@v.co for v in m.vertices]
assert len(B.data.objects)==3
assert L.location.length < 1e-5
assert all(abs(s-1)<1e-5 for s in L.scale)
assert m.uv_layers.active and len(m.materials)==1
assert all(math.isfinite(u) and 0<=u<=1 for l in m.uv_layers.active.data for u in l.uv)
for name,d in [('LanceTip',2.66),('LanceBase',1.72)]:
    marker=B.data.objects[name]
    assert marker.parent==L and (marker.location-Vector((0,0,d))).length<1e-5
    assert (marker.matrix_world.translation-Vector((0,-d,0))).length<1e-5
front=-min(p.y for p in coords)
rear=max(p.y for p in coords)
assert abs(front-2.66)<1e-5 and abs(rear-1.18)<1e-5
assert min((p-B.data.objects['LanceTip'].matrix_world.translation).length for p in coords)<.0005
b=bmesh.new()
b.from_mesh(m)
assert all(e.is_manifold and e.is_contiguous for e in b.edges)
assert all(f.calc_area()>1e-12 for f in b.faces)
b.free()
assert all(t.area>1e-13 for t in m.loop_triangles)
assert len(B.data.materials)>0 and any(img.size[0]==256 for img in B.data.images)
for fn in ('Lance_BaseColor.png','Lance_Metallic.png'):
    assert B.data.images.load(str(P/fn)).size[:]==(256,256)
from mathutils.bvhtree import BVHTree
G=[set() for v in m.vertices]
for e in m.edges:
    a,c=e.vertices
    G[a].add(c)
    G[c].add(a)
seen=set()
pieces=[]
vv=[v.co for v in m.vertices]
for j in range(len(G)):
    if j in seen:continue
    todo=[j]
    ids=set()
    while todo:
        i=todo.pop()
        if i in seen:continue
        ids.add(i)
        seen.add(i)
        todo.extend(G[i])
    faces=[list(f.vertices) for f in m.polygons if f.vertices[0] in ids]
    pieces.append((ids,BVHTree.FromPolygons(vv,faces)))
print('parts',len(pieces))
seen={0}
while True:
    prev=len(seen)
    for i,(ids,tree) in enumerate(pieces):
        if i in seen:continue
        for j in seen:
            if tree.overlap(pieces[j][1]):
                seen.add(i);break
    if prev==len(seen):break
print('connected',len(seen))
for i,(ids,_) in enumerate(pieces):
    if i not in seen:print('stray',i,min(ids),vv[min(ids)])

assert len(seen)==len(pieces), 'Detached geometry'
data=dict(tool='Blender '+B.app.version_string+' FBX round trip',mesh='Lance',unit='m',forward_local='+Z',
    grip=[0,0,0],LanceBase=[0,0,1.72],LanceTip=[0,0,2.66],back=round(-rear,5),length=round(front+rear,5),
    vertices=len(m.vertices),triangles=len(m.loop_triangles),materials=len(m.materials),uv_channels=len(m.uv_layers),
    closed_components=len(pieces),overlap_connected=len(seen),degenerate_triangles=0,
    status='Blender checked, Unity and art review pending')
print(json.dumps(data,indent=2))
(P/'checks.json').write_text(json.dumps(data,indent=2)+'\n')
