"""Blender -b -t 4 --factory-startup -P palace_doors.py
Articulate the three existing ground-floor screen doors of the historic Wangqi hall.
No extra polygons, no regenerated buildings. Export pivot groups without destroying
the consolidated scene used for other views. Run after the original map export.
"""
from pathlib import Path
import bpy
import struct
from collections import defaultdict, Counter

root=Path(__file__).resolve().parent/'Maps'
bpy.ops.wm.open_mainfile(filepath=str(root/'FourBattlefields.blend'))
scene=next(s for s in bpy.data.scenes if s.name.startswith("04"))
read={}
with (root/'Wangqi.bin').open('rb') as f:
    for _ in range(struct.unpack('<i',f.read(4))[0]):
        k,mode,r,g,b,v,n=struct.unpack('<ii3Bii',f.read(19))
        read[k]=(mode,r,g,b,v,n)
        f.seek((v+n)*12,1)
    assert f.read()==b''
span=44.85*.828/11
cuttypes={3,19,25,26,28}
channels=defaultdict(list)
groups={}
room=0
faces=Counter()
def door(key,face):
    x,y,z=face.center
    if key not in cuttypes or not (103.77<y<104.22 and 2.66<z<7.91):return -1
    if key==26:return 2 if 1.55<x<5.14 else -1
    if key==19 and z>4.7:return -1
    # Shared post edge, use the inside of the current section.
    x-=face.normal.x*.014
    panel=round(x/span)+1
    if panel not in (0,1,2):return -1
    return panel
for ob in scene.objects:
    if not ob.name.startswith('Wangqi-'):continue
    k=int(ob.name.split('-')[1])
    mesh=ob.data
    mode,r,g,b,v,n=read[k]
    assert len(mesh.vertices)==v
    # Recess the existing back of the portico for inward door swing.
    if k==26:
        for vertex in mesh.vertices:
            x,y,z=vertex.co
            if abs(y-104.55)<.005 and abs(abs(x)-44.85*.823/2)<.002 and (abs(z-2.67)<.002 or abs(z-9.701)<.002):
                vertex.co.y=108.39
                room+=1
    mesh.update()
    mesh.calc_loop_triangles()
    assert len(mesh.loop_triangles)==n
    labels={}
    if k in cuttypes:
        labels={f.index:door(k,f) for f in mesh.polygons}
    for tri in mesh.loop_triangles:
        panel=labels.get(tri.polygon_index,-1)
        ident=k+100*(1+panel)
        channels[ident].append(tuple(tri.vertices)[::-1])
        if panel>=0:faces[panel,k]+=1
        groups[ident]=ob
    for panel in range(3):
        ident=100*(panel+1)+k
        if not channels.get(ident):continue
        vgroup=ob.vertex_groups.new(name=('WestScreen','MainScreen','EastScreen')[panel])
        vgroup.add(sorted({index for tri in channels[ident] for index in tri}),1,'REPLACE')
assert room==12,room
for panel in range(3):
    assert faces[panel,28]==faces[panel,19]==12,(panel,faces)
    if panel!=2:assert faces[panel,3]==12 and faces[panel,25]==84,faces
assert faces[2,26]==24,faces
triangles=sum(len(s) for s in channels.values())
assert triangles==sum(row[-1] for row in read.values())
with (root/'WangqiHall.bin').open('wb') as f:
    f.write(struct.pack('<i',len(channels)))
    for ident,tris in sorted(channels.items()):
        verts=groups[ident].data.vertices
        remap={i:j for j,i in enumerate(sorted({i for tri in tris for i in tri}))}
        f.write(struct.pack('<ii3Bii',ident,*read[ident%100][:4],len(remap),len(tris)))
        for index in remap:
            x,y,h=verts[index].co
            f.write(struct.pack('<fff',x,h,y))
        for tri in tris:f.write(struct.pack('<iii',*(remap[i] for i in tri)))
# Save just the hinged hall scene for further rig adjustments, without touching the original.
for other in list(bpy.data.scenes):
    if other!=scene:bpy.data.scenes.remove(other)
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(root/'WangqiHall.blend'),compress=True)
print("Wangqi screen joints",faces,"triangles preserved",triangles)
