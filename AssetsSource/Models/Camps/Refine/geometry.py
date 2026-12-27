"""Measure and place the imported tent, keeping every Studio triangle and UV seam."""
from math import cos, sin, radians, sqrt
import hashlib
import bpy
from mathutils import Matrix, Vector, kdtree
import numpy as np
from source_review import check

def vec(v):
    return [round(float(x),6) for x in v]

def raw(seq,name,n=3,dtype=np.float32):
    a=np.empty((len(seq),n),dtype=dtype)
    seq.foreach_get(name,a.ravel())
    return a

def xyz(obj):
    m=np.asarray(obj.matrix_world)
    return raw(obj.data.vertices,"co")@m[:3,:3].T + m[:3,3]

def world_normals(obj):
    m=np.asarray(obj.matrix_world)[:3,:3]
    n=raw(obj.data.corner_normals,"vector")@np.linalg.inv(m)
    length=np.linalg.norm(n,axis=1,keepdims=True)
    check(np.isfinite(n).all() and np.all(length>1.e-7), "Missing or invalid normals")
    return n/length

def uv(obj):
    check(obj.data.uv_layers.active is not None,"No UV set on "+obj.name)
    return raw(obj.data.uv_layers.active.data,"uv",2)

def index(obj):
    return raw(obj.data.loops,"vertex_index",1,np.int32).ravel()

def vertices(objects):
    return np.concatenate([xyz(o) for o in objects])

def model_import(path,expected_tris):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version=0
    bpy.context.scene.unit_settings.system="METRIC"
    bpy.context.scene.unit_settings.scale_length=1.
    bpy.ops.import_scene.gltf(filepath=str(path),merge_vertices=False,import_shading='NORMALS',
                              import_pack_images=True,import_merge_material_slots=False)
    bpy.context.view_layer.update()
    meshes=[o for o in bpy.context.scene.objects if o.type=="MESH"]
    check(meshes and all(o.data.uv_layers and o.data.materials for o in meshes),"No textured Studio mesh")
    check(all(not o.modifiers and o.data.users==1 for o in meshes),"Inspect instancing or modifiers first")
    check(all(len(o.data.loops)==3*len(o.data.polygons) for o in meshes),"Non-triangular faces")
    check(sum(len(o.data.polygons) for o in meshes)==expected_tris,"GLB triangle count changed during import")
    check(not any(o.type not in ("MESH","EMPTY") for o in bpy.context.scene.objects),"Unexpected embedded objects")
    return meshes

def hull_xy(points):
    # The hull is strictly for measurement. No vertices or faces are created.
    def cross(a,b,c):
        return (b[0]-a[0])*(c[1]-a[1])-(b[1]-a[1])*(c[0]-a[0])
    def side(ordered):
        result=[]
        for xy in ordered:
            while len(result)>1 and cross(result[-2],result[-1],xy)<=0:result.pop()
            result.append(xy)
        return result[:-1]
    ordered=sorted(set((float(p[0]),float(p[1])) for p in points))
    return side(ordered)+side(reversed(ordered))

def circle(points):
    def pair(a,b):
        x,y=(a[0]+b[0])*.5,(a[1]+b[1])*.5
        return x,y,(x-a[0])**2+(y-a[1])**2
    def has(c,p):
        return c and (p[0]-c[0])**2+(p[1]-c[1])**2<=c[2]+1.e-12
    def triple(a,b,c):
        x1,y1=b[0]-a[0],b[1]-a[1]
        x2,y2=c[0]-a[0],c[1]-a[1]
        det=2*(x1*y2-x2*y1)
        if abs(det)<1.e-14:return max(pair(a,b),pair(a,c),pair(b,c),key=lambda v:v[2])
        q1,q2=x1*x1+y1*y1,x2*x2+y2*y2
        x,y=(q1*y2-q2*y1)/det,(x1*q2-x2*q1)/det
        return a[0]+x,a[1]+y,x*x+y*y
    boundary=hull_xy(points)
    c=None
    for i,a in enumerate(boundary):
        if has(c,a):continue
        c=(*a,0.)
        for j,b in enumerate(boundary[:i]):
            if has(c,b):continue
            c=pair(a,b)
            for d in boundary[:j]:
                if not has(c,d):c=triple(a,b,d)
    check(c is not None and c[2]>0 and all(has(c,p) for p in boundary),"Unusable ground footprint")
    return c[0],c[1],sqrt(c[2])

def fit(objects,radius,front,bury):
    check(0<=bury<=.14 and radius>1,"Check terrain burial and radius")
    p=vertices(objects)
    check(np.isfinite(p).all(),"Non-finite coordinates")
    x,y,r=circle(p)
    z=float(p[:,2].min())
    scale=radius/r
    # Front is measured from +Y in Blender, towards +X. After the yaw,
    # the door is +Y. Export -Z forward, Y up, then Unity flips FBX X.
    shift=Matrix.Translation((0.,0.,-bury)) @ Matrix.Scale(scale,4)
    conversion=shift @ Matrix.Rotation(radians(front),4,'Z') @ Matrix.Translation((-x,-y,-z))
    for obj in objects:
        transform=conversion @ obj.matrix_world
        check(transform.to_3x3().determinant()>0,"Mirrored input, inspect winding separately")
        before=world_normals(obj)
        desired=before @ np.asarray(Matrix.Rotation(radians(front),3,'Z')).T
        uv0=uv(obj)
        obj.parent=None
        obj.matrix_world=Matrix.Identity(4)
        obj.data.transform(transform)
        obj.data.update()
        obj.data.normals_split_custom_set(desired.tolist())
        obj.data.update()
        check(np.array_equal(uv0,uv(obj)),"UV moved during normalization")
    for obj in tuple(bpy.context.scene.objects):
        if obj.type=="EMPTY" and not obj.children:bpy.data.objects.remove(obj,do_unlink=True)
    bpy.context.view_layer.update()
    final=vertices(objects)
    check(np.abs(np.linalg.norm(final[:,:2],axis=1).max()-radius)<.0001,"Scaled radius differs")
    check(abs(final[:,2].min()+bury)<.0001,"Ground alignment differs")
    return dict(source_center=vec((x,y,z)),source_radius=round(r,7),uniform_scale=round(scale,8),
                selected_front_degrees=front,burial_m=bury,local_transform=[vec(row) for row in conversion])

def report(obj):
    points=xyz(obj)
    ids=index(obj).reshape(-1,3)
    u=uv(obj).reshape(-1,3,2)
    n=world_normals(obj).reshape(-1,3,3)
    check(len(ids) and len(ids)==len(u)==len(n) and np.isfinite(u).all(),"Invalid triangle attributes")
    faces=points[ids]
    cross=np.cross(faces[:,1]-faces[:,0],faces[:,2]-faces[:,0])
    size=np.linalg.norm(cross,axis=1)
    flat=size<=1.e-10
    dots=np.sum(cross[:,None,:]*n,axis=2)/np.maximum(size[:,None],1.e-13)
    # Count geometric borders after grouping only coincident positions in a
    # scratch array. The original seam splits remain exactly as imported.
    _,lookup=np.unique(np.round(points,5),axis=0,return_inverse=True)
    triangle=lookup.ravel()[ids]
    edges=triangle[:,[0,1,1,2,2,0]].reshape(-1,2)
    _,edge_id,counts=np.unique(np.sort(edges,axis=1),axis=0,return_inverse=True,return_counts=True)
    winding=np.bincount(edge_id.ravel(),weights=np.where(edges[:,0]<edges[:,1],1,-1))
    a,b=u[:,1]-u[:,0],u[:,2]-u[:,0]
    area=np.abs(a[:,0]*b[:,1]-a[:,1]*b[:,0])
    return dict(name=obj.name,vertices=len(points),triangles=len(ids),slots=len(obj.material_slots),
                source_custom_normals=bool(obj.data.has_custom_normals),
                bounds=[vec(points.min(axis=0)),vec(points.max(axis=0))],
                uv_range=[vec(u.min(axis=(0,1))),vec(u.max(axis=(0,1)))],
                uv_sha256=hashlib.sha256(u.tobytes()).hexdigest(),
                flat_faces=int(flat.sum()),flat_uv_faces=int((area<1.e-12).sum()),
                border_edges=int((counts==1).sum()),overconnected_edges=int((counts>2).sum()),
                same_winding_pairs=int(((counts==2)&(winding!=0)).sum()),
                inverted_corners=int((dots<-.1).sum()),surface_area=float(size.sum()/2),
                signed_volume=float(np.sum(faces[:,0]*cross)/6))

def placement(objects,site):
    p=vertices(objects)
    ux,uy,uz=-p[:,0],p[:,2],-p[:,1]
    unity=np.stack([ux,uy,uz],axis=1)
    lower=unity[uy<=.25]
    check(len(lower),"No ground contact")
    spans=np.ptp(unity,axis=0)
    reach=float(np.hypot(ux,uz).max())
    check(reach<=site[3]+.0001,"Footprint exceeds the reserved circle")
    low,high=lower.min(axis=0),lower.max(axis=0)
    return dict(anchor_unity=vec((site[1],.60,site[2])),door_direction=[0,0,-1],root_scale=1,
        radius_limit=site[3],horizontal_radius=round(reach,5),
        local_aabb=[vec(unity.min(axis=0)),vec(unity.max(axis=0))],size_m=vec(spans),
        approx_sight_ceiling=round(.6+float(uy.max()),4),
        ground_quantiles_m=vec(np.quantile(uy,[0,.001,.005,.01,.025,.05])),
        lower_aabb=[vec(low),vec(high)],shadow_center_xz=vec(((low+high)*.5)[[0,2]]),
        shadow_half_extents_xz=vec(((high-low)*.48)[[0,2]]))

def corners(objects):
    return np.concatenate([np.column_stack((xyz(o)[index(o)],uv(o),world_normals(o))) for o in objects])

def roundtrip(original,path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(path),use_anim=False,use_image_search=False,use_custom_normals=True)
    bpy.context.view_layer.update()
    objects=[o for o in bpy.context.scene.objects if o.type=='MESH']
    check(objects, "Export cannot be read back")
    returned=corners(objects)
    check(original.shape==returned.shape,"Face corner count changed after FBX conversion")
    tree=kdtree.KDTree(len(returned))
    for i,p in enumerate(returned[:,:3]):tree.insert(p,i)
    tree.balance()
    worst_position=worst_uv=0.
    worst_cosine=1.
    issues=[]
    for i,p in enumerate(original):
        matches=tree.find_range(p[:3],.00005)
        if not matches:
            issues.append((i,"position"))
            continue
        uv_error,_,j,dist=min((float(max(abs(p[3]-returned[j,3]),abs(p[4]-returned[j,4]))),
            -float(np.dot(p[5:],returned[j,5:])),j,dist) for _,j,dist in matches)
        if uv_error>.00001:
            issues.append((i,"uv"))
            continue
        worst_position=max(worst_position,dist)
        worst_uv=max(worst_uv,uv_error)
        # Multiple loops can share one seam, and normals can split there.
        similar=[k for _,k,_ in matches if abs(p[3]-returned[k,3])<.00001 and abs(p[4]-returned[k,4])<.00001]
        best=max(float(np.dot(p[5:],returned[k,5:])) for k in similar)
        worst_cosine=min(worst_cosine,best)
    check(not issues,"FBX changed %d corners: %s"%(len(issues),issues[:3]))
    check(worst_cosine>.997,"FBX normal disagreement: %.6f"%worst_cosine)
    return dict(triangles=len(returned)//3,matched_corners=len(returned),
        max_position_error_m=round(worst_position,8),max_uv_error=round(worst_uv,9),
        min_normal_cosine=round(worst_cosine,7))
