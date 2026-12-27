"""Fenghuo / Zixiao. Recreate only in the prototype directory. Blender 5."""
import bpy as B, bmesh, math, random, zlib, struct
from math import sin,cos,pi
from mathutils import Vector, Quaternion
from pathlib import Path
P=Path(__file__).resolve().parent
B.ops.wm.read_factory_settings(use_empty=True)
sc=B.context.scene
sc.unit_settings.system='METRIC'
sc.unit_settings.scale_length=1
random.seed(832)
# One atlas. 16 swatches, each with its own edge padding. RGBA mask = metal R, smoothness A.
colors=['171323','48304b','7b4059','49251a','966032','d99345','ffd883','fff0ba',
        '293c58','71889d','b9d3e4','ecf8ff','580e26','ad112a','da3236','8734d9']
metal=[.17,.03,.03,.65,.75,.79,.78,.71,.8,.78,.77,.59,.02,.02,.03,.35]
gloss=[.63,.31,.41,.35,.42,.52,.62,.75,.47,.54,.65,.74,.35,.41,.5,.8]
def chunk(name,p):
    return struct.pack('!I',len(p))+name+p+struct.pack('!I',zlib.crc32(name+p))
def atlas(mask):
    f=P/('Lance_Metallic.png' if mask else 'Lance_BaseColor.png')
    rows=[]
    for y in range(255,-1,-1):
        line=bytearray([0])
        for x in range(256):
            j=x//64+4*(y//64)
            grain=random.random()-.5
            base=bytes.fromhex(colors[j])
            if mask: line.extend([round(metal[j]*255),0,0,round(gloss[j]*255+grain*13)])
            else:
                v=1+.058*grain+.022*sin((x%64)*1.8+y*.13)
                line.extend([min(255,round(b*v)) for b in base]+[255])
        rows.append(bytes(line))
    f.write_bytes(b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('!2I5B',256,256,8,6,0,0,0))+chunk(b'IDAT',zlib.compress(b''.join(rows),9))+chunk(b'IEND',b''))
    return B.data.images.load(str(f))
mat=B.data.materials.new('Lance')
mat.use_nodes=True
nt=mat.node_tree
bs=nt.nodes.get('Principled BSDF')
for mask in [False,True]:
    t=nt.nodes.new('ShaderNodeTexImage')
    t.image=atlas(mask)
    t.location=(-780,350 if not mask else -100)
    if mask:
        t.image.colorspace_settings.name='Non-Color'
        t.image.alpha_mode='CHANNEL_PACKED'
        s=nt.nodes.new('ShaderNodeSeparateColor')
        s.location=(-410,0)
        inv=nt.nodes.new('ShaderNodeMath')
        inv.operation='SUBTRACT'
        inv.inputs[0].default_value=1.
        inv.location=(-410,-180)
        nt.links.new(t.outputs[0],s.inputs[0]);nt.links.new(s.outputs[0],bs.inputs['Metallic'])
        nt.links.new(t.outputs[1],inv.inputs[1]);nt.links.new(inv.outputs[0],bs.inputs['Roughness'])
    else:
        nt.links.new(t.outputs[0],bs.inputs['Base Color'])
V=[];F=[];C=[];S=[]
sections={}
def face(indices,c,s=False):
    F.append(indices);C.append(c);S.append(s)
def rail(path,c,smooth=False):
    base=len(V);n=len(path[0])
    for l,row in enumerate(path):
        pos=len(V)
        V.extend([(x,-z,y) for x,y,z in row])
        if l:
            for i in range(n):
                a,b=pos+i,pos+(i+1)%n
                face([a-n,b-n,b,a],c if isinstance(c,int) else c(l-1,i),smooth)
    face(list(reversed(range(base,base+n))),c if isinstance(c,int) else c(0,0))
    face(list(range(pos,pos+n)),c if isinstance(c,int) else c(len(path)-2,0))
def lathe(zr,c,n=10,smooth=True):
    rail([[(r*cos(i*2*pi/n),r*sin(i*2*pi/n),z) for i in range(n)] for z,r in zr],
         c if isinstance(c,int) else lambda l,i:c[l],smooth)
def wire(points,r,c,n=5,smooth=True):
    pp=[Vector(a) for a in points]
    e=Vector((0,1,0))
    rows=[]
    for j,p in enumerate(pp):
        d=(pp[min(j+1,len(pp)-1)]-pp[max(0,j-1)]).normalized()
        if abs(d.dot(e))>.98:e=Vector((1,0,0))
        v=d.cross(e).normalized();e=v.cross(d).normalized()
        rows.append([p+(e*cos(2*pi*i/n)+v*sin(2*pi*i/n))*(r if type(r)!=list else r[j]) for i in range(n)])
    rail(rows,c,smooth)
def band(z,r=.03,h=.01,c=6,n=10):
    lathe([(z-h,r*.85),(z-.62*h,r),(z+.62*h,r),(z+h,.86*r)],[4,c,7],n)
sections['Shaft']=len(V)
# Dark lacquer and bronze ferrules
lathe([(-1.15,.024),(-.11,.022),(.17,.0215),(1.91,.024)],0)
sections['Heel']=len(V)
lathe([(-1.18,.012),(-1.173,.027),(-1.15,.038),(-1.133,.038),(-1.12,.028),(-1.068,.029),(-1.061,.023)],[9,10,8,6,4,7])
# Fluted end cap
for j in range(8):
    a=pi*j/4
    wire([(cos(a)*r,sin(a)*r,z) for r,z in [(.029,-1.125),(.031,-1.11),(.031,-1.08),(.028,-1.065)]],[.001,.004,.004,.001],6,4)
sections['Bands']=len(V)
for z in [-1.105,-1.082,-.87,-.84,.85,.88,1.27,1.30]:band(z,.027,.007)
for z in (-.854,.865,1.285):
    lathe([(z-.014,.024),(z+.014,.024)],4)
    for j in range(5):
        wire([(.025*cos((j+t)*2*pi/5),.025*sin((j+t)*2*pi/5),z+.010*sin(2*pi*t)) for t in (0,.25,.5,.75,1)],.0025,6,4)
sections['Grip']=len(V)
for z,h in [(-.02,.145),(.564,.162)]:
    reeds=[(z-h,.022)]
    for j in range(11):
        a=z-h+2*h*j/11;b=a+2*h/11
        reeds.extend([(a+.003,.024),(b-.003,.024),(b,.022)])
    lathe(reeds,[v for j in range(11) for v in (0,1 if j%3 else 2,0)],9)
    for u in (z-h,z+h):band(u,.027,.009)
    wire([(.024*cos(i*pi/5),.024*sin(i*pi/5),z-h+.006+(2*h-.012)*i/45) for i in range(46)],.0014,4,4)

sections['Guard']=len(V)
lathe([(.126,.022),(.145,.039),(.158,.061),(.166,.062),(.17,.05),(.185,.036),(.203,.023)],[4,5,7,3,6,4],12,False)
band(.203,.026,.007)
sections['Blade']=len(V)
# Ridged, hollow-ground leaf blade with raised center and icy cutting bevels
outline=[(-1,0),(-.77,.42),(-.31,.73),(-.125,.6),(0,1),(.125,.6),(.31,.73),(.77,.42),(1,0)]
outline+= [(x,-y) for x,y in reversed(outline[1:-1])]
profiles=[(1.965,.029,.021),(2.11,.046,.029),(2.172,.072,.028),(2.207,.088,.027),(2.26,.076,.026),(2.45,.056,.020),(2.56,.032,.013),(2.66,.00032,.00024)]
rail([[(x*w,y*d,z) for x,y in outline] for z,w,d in profiles],lambda j,i:[11,9,8,10,11,8,10,11][i%8])
sections['Socket']=len(V)
lathe([(1.82,.025),(1.84,.048),(1.91,.05),(1.97,.056),(2.01,.043),(2.11,.039)],[5,3,4,6,4],12)
for z,r in [(1.81,.048),(1.836,.054),(1.88,.056),(1.961,.059)]:band(z,r,.009)
# Two pairs of gilded flame fins framing the amethyst boss
sections['WingCrest']=len(V)
# Low key support backing under the winged crest
lathe([(1.816,.038),(1.845,.047),(1.906,.053),(1.935,.049)],[3,4,3],10)
for m in (-1,1):
    for side in (-1,1):
        for k in range(3):
            shape=[(.012,1.917),(.042,1.967),(.071,2.034),(.08,2.091),(.071,2.128),(.092,2.177)]
            path=[(side*(x+.012*k),m*(.036-.007*k),z-.066*k) for x,z in shape]
            wire(path,[.014,.026,.023,.015,.01,.0008],lambda j,i: [5,6,5,4,3,6][i],6,False)
            wire([(x,y+m*r,z) for (x,y,z),r in zip(path,[.01,.019,.018,.012,.007,.001])],[.003,.007,.005,.004,.003,.0006],7,5)
            # Inlaid line along the crest which circles the lower boss
            wire([(side*x,m*(y-.007*k),z-.066*k) for x,y,z in [(.025,.058,1.935),(.038,.061,1.965),(.055,.059,2.007),(.070,.058,2.033),(.077,.052,2.07),(.074,.046,2.106)]],[.0008,.004,.004,.003,.002,.0004],4,4)
        wire([(side*x,m*y,z) for x,y,z in [(.016,.05,1.969),(.035,.048,2.017),(.026,.041,2.078),(.013,.03,2.12),(.005,.022,2.195)]],[.008,.012,.009,.006,.0005],6)
        wire([(side*x,m*y,z) for x,y,z in [(.015,.018,2.161),(.043,.016,2.20),(.049,.015,2.235),(.035,.016,2.264),(.017,.017,2.33),(.008,.012,2.449)]],[.001,.004,.005,.005,.003,.0002],6)
    for w,h,y0,y1,c in [(.037,.064,.039,.065,6),(.026,.051,.059,.07,3),(.022,.046,.066,.084,15)]:
        rail([[(w*r*cos(a*pi/4),m*y,2.018+h*r*sin(a*pi/4)) for a in range(8)] for y,r in [(y0,.92),((y0+y1)/2,1),(y1,.44)]],c)
sections['Crown']=len(V)
# Trefoil engraving and chased bands
for j in range(10):
    points=[]
    for q in range(6):
        a=(j+q/5)*2*pi/10
        points.append((.05*cos(a),.05*sin(a),1.872-.024*sin(pi*q/5)))
    wire(points,.0038,6,4)
sections['Silk']=len(V)
# Directional silk tufts with staggered layered locks
for j in range(23):
    a=j*2*pi/23
    l=random.uniform(.298,.451)
    def strand(t):
        r=.034+.062*(1-math.exp(-7*t))+.011*sin(6*t)+.023*t**6
        b=a+.145*sin(5*t+.62*j)
        return (r*cos(b)-.082*t*t,r*sin(b)*.86-.03*t,1.822-l*t)
    w=[.012,.021,.023,.023,.020,.017,.011,.0005]
    wire([strand(t/7) for t in range(8)],w,lambda k,i:[12,13,13,14,13][(j+i)%5],5)
    if j%2==0:
        fiber=[]
        for q in range(8):
            x,y,z=strand(q/7)
            if q==0:
                fiber.append((x*.80,y*.80,1.845))
            else:
                fiber.append((x+(.002+w[q])*cos(a),y+(.002+w[q])*sin(a),z-.033*(q/7)**3))
        wire(fiber,[.002,.003,.003,.004,.003,.002,.002,.0003],14 if j%3==0 else 12,3)
mesh=B.data.meshes.new('Lance')
mesh.from_pydata(V,[],F)
uv=mesh.uv_layers.new(name='Atlas')
for p,c,s in zip(mesh.polygons,C,S):
    p.use_smooth=s
    for i,li in enumerate(p.loop_indices):
        a=2*pi*i/p.loop_total+pi*.25
        uv.data[li].uv=((c%4+.5+.46*cos(a))*.25,(c//4+.5+.46*sin(a))*.25)
bm=bmesh.new();bm.from_mesh(mesh)
bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces))
assert all(e.is_manifold for e in bm.edges)
assert all(f.calc_area()>1e-12 for f in bm.faces)
bm.to_mesh(mesh);bm.free();mesh.update()
def obj(name,data,pos=(0,0,0)):
    o=B.data.objects.new(name,data);sc.collection.objects.link(o);o.location=pos;return o
lance=obj('Lance',mesh);mesh.materials.append(mat)
for (name,start),end in zip(sections.items(),list(sections.values())[1:]+[len(V)]):
    assert end>start
    lance.vertex_groups.new(name=name).add(list(range(start,end)),1.,'REPLACE')
for name,z in [('LanceBase',1.72),('LanceTip',2.66)]:
    marker=obj(name,None,(0,-z,0));marker.empty_display_size=.045;marker.parent=lance
B.ops.object.select_all(action='SELECT')
B.context.view_layer.objects.active=lance
B.ops.export_scene.fbx(filepath=str(P/'Lance.fbx'),axis_forward='-Z',axis_up='Y',bake_space_transform=True,
    apply_scale_options='FBX_SCALE_UNITS',use_selection=True,object_types={'EMPTY','MESH'},bake_anim=False,path_mode='RELATIVE')
print('CHECK',len(V),len(mesh.loop_triangles))
sc.world=B.data.worlds.new('Indigo')
sc.world.use_nodes=True
world=sc.world.node_tree
bg=world.nodes.get("Background")
bg.inputs[0].default_value=(.012,.016,.026,1.)

def place(o,x,y,z,aim):
    o.location=(x,-z,y)
    o.rotation_euler=((Vector((0,-aim,0))-o.location).to_track_quat('-Z','Y') @ __import__('mathutils').Quaternion((0,0,1),pi)).to_euler()
for x,y,z,power,col,sz in [(-1.5,1.2,3.5,92,(1,.87,.68),1.7),(.9,-.75,2.2,71,(.5,.72,1),1.4),(1,1,1.2,45,(1,.87,.92),.75),(-1.2,-.4,.25,128,(1,.5,.24),2.5),(1.2,.5,-1.2,48,(.57,.7,1),1.5)]:
    light=B.data.lights.new('Softbox','AREA');light.energy=power;light.color=col;light.size=sz
    place(obj('Softbox',light),x,y,z,1.7)
sc.render.engine='CYCLES';sc.cycles.samples=18;sc.cycles.use_denoising=True
sc.view_settings.view_transform='AgX'
sc.view_settings.look='AgX - Medium High Contrast'
sc.render.resolution_percentage=100
B.context.preferences.filepaths.save_version=0
def shot(name,h,w,z,scale,x):
    cam=B.data.cameras.new(name);cam.type='ORTHO';cam.ortho_scale=scale
    sc.camera=obj(name,cam);place(sc.camera,x,4,z,z)
    sc.camera.rotation_euler=(Quaternion((0,1,0),math.atan2(x,4)) @ Quaternion((0,0,1),pi)).to_euler()
    sc.render.resolution_x=w;sc.render.resolution_y=h;sc.render.filepath='//'+name+'.png'
    if name=='Blade':
        B.ops.object.select_all(action='DESELECT')
        lance.select_set(True)
        B.context.view_layer.objects.active=lance
        for a in B.context.screen.areas:
            if a.type=='VIEW_3D':
                a.spaces.active.region_3d.view_perspective='CAMERA'
                a.spaces.active.shading.color_type='TEXTURE'
        for tex in B.data.images:
            if tex.source=='FILE':tex.filepath='//'+Path(tex.filepath).name
        B.ops.wm.save_as_mainfile(filepath=str(P/'Zixiao.blend'),relative_remap=False)
    B.ops.render.render(write_still=True)
shot('Blade',1300,620,2.00,1.415,.85)
shot('Lance',1700,230,.74,4.05,0)
shot('Grip',850,350,.24,1.045,.55)
