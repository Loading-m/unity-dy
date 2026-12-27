"""Fenghuo / Hanxing. One original lacquered bow, bodkin and back quiver.
Run in Blender 5. Coordinates in recipe are lateral, up, shooting direction, metres.
"""
import bpy as B, bmesh, random, zlib, struct
from math import pi, sin, cos, exp, atan2
from mathutils import Vector as Vec, Quaternion
from pathlib import Path
P=Path(__file__).resolve().parent
B.context.preferences.filepaths.save_version=0
# Sixteen padded, grain-matched swatches. Shader uses sRGB base + linear metal R, gloss A.
colors='17141d 37211e 6d3622 b27942 683819 c37c36 f8c567 fce5a0 0e2329 135359 32b1a6 5f0c23 b82426 53617a c5daec f0dcbb'.split()
metal=[.02,.08,.02,.03,.65,.82,.78,.72,.18,.2,.28,.04,.02,.74,.85,.03]
gloss=[.28,.53,.38,.49,.44,.57,.61,.67,.58,.55,.87,.37,.43,.6,.69,.27]
def chunk(n,p):
    return struct.pack('!I',len(p))+n+p+struct.pack('!I',zlib.crc32(n+p))
def atlas():
    random.seed(3217)
    rgb=bytearray()
    msk=bytearray()
    for y in reversed(range(512)):
        rgb.append(0)
        msk.append(0)
        for x in range(512):
            i=x//128+y//128*4
            grain=random.random()-.5
            v=grain*.16
            if i in [1,3,8]:
                a=x*.38+1.3*sin(y*.06)+sin(x*.13)
                v+=.07*sin(a)+.046*sin(3*a)
            if i in (2,9):
                d=((x+6*(y//10%2))%12-6)**2+((y%10)-5)**2
                v+=.11*(d>20)+.12*grain
            if i in (12,11,15):v+=.11*sin(1.53*x+.58*y)
            if 4<=i<=7:v+=.056*sin(.2*x+.35*y+sin(.34*y))
            rgb.extend([min(255,round(c*(1+v))) for c in bytes.fromhex(colors[i])]+[255])
            msk.extend([round(metal[i]*255),0,0,round((gloss[i]+.3*v)*255)])
    for n,buf in [('Albedo',rgb),('Metallic',msk)]:
        (P/(n+'.png')).write_bytes(b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('!2I5B',512,512,8,6,0,0,0))+chunk(b'IDAT',zlib.compress(buf,9))+chunk(b'IEND',b''))
def surface():
    mat=B.data.materials.new('Hanxing')
    mat.use_nodes=True
    t=mat.node_tree
    b=t.nodes.get('Principled BSDF')
    for k,name in enumerate(['Albedo','Metallic']):
        a=t.nodes.new('ShaderNodeTexImage')
        a.location=(-820,340-390*k)
        a.image=B.data.images.load(str(P/(name+'.png')))
        if not k:t.links.new(a.outputs[0],b.inputs['Base Color'])
        else:
            a.image.colorspace_settings.name='Non-Color'
            a.image.alpha_mode='CHANNEL_PACKED'
            s=t.nodes.new('ShaderNodeSeparateColor')
            s.location=(-390,0)
            inv=t.nodes.new('ShaderNodeMath')
            inv.operation='SUBTRACT'
            inv.inputs[0].default_value=1
            inv.location=(-390,-210)
            t.links.new(a.outputs[0],s.inputs[0]);t.links.new(s.outputs[0],b.inputs['Metallic'])
            t.links.new(a.outputs[1],inv.inputs[1]);t.links.new(inv.outputs[0],b.inputs['Roughness'])
    return mat
def xyz(p):return Vec((p[0],-p[2],p[1]))
def group(n):groups[n]=len(verts)
def skin(rings,col,smooth=False,loop=False):
    n=len(rings[0]);a=len(verts)
    def face(ids,uv,c,s=False):
        faces.append(ids)
        uvs.append([((c%4+.05+.9*x)*.25,(c//4+.05+.9*y)*.25) for x,y in uv]);smoothing.append(s)
    def tex(j,i):return col(j,i) if callable(col) else col
    for j,row in enumerate(rings):
        p=len(verts)
        verts.extend([xyz(v) for v in row])
        if j==0:continue
        for i in range(n):
            q,r=p+i,p+(i+1)%n
            face([q-n,r-n,r,q],[(u/n,v/(len(rings)-1)) for u,v in [(i,j-1),(i+1,j-1),(i+1,j),(i,j)]],tex(j-1,i),smooth)
    if loop:
        for i in range(n):
            idx=(i+1)%n
            face([p+i,p+idx,a+idx,a+i],[(i/n,.8),(i/n+1/n,.8),(i/n+1/n,1.),(i/n,1.)],tex(len(rings)-2,i),smooth)
        return
    cap=[(.5+.5*cos(2*pi*i/n),.5+.5*sin(2*pi*i/n)) for i in range(n)]
    face(list(reversed(range(a,a+n))),cap[::-1],tex(0,0))
    face(list(range(p,p+n)),cap,tex(len(rings)-2,0))
def roundY(profile,c,n=12,smooth=True):
    skin([[(x+w*cos(i*2*pi/n),h,z+d*sin(i*2*pi/n)) for i in range(n)] for x,h,z,w,d in profile],c,smooth)
def wire(points,r,c,n=5):
    path=[Vec(p) for p in points];axis=Vec((1,0,0));rings=[]
    for j,p in enumerate(path):
        f=(path[min(j+1,len(path)-1)]-path[max(j-1,0)]).normalized()
        if abs(axis.dot(f))>.95:axis=Vec((0,1,0))
        v=f.cross(axis).normalized();axis=v.cross(f)
        w=r if type(r)!=list else r[j]
        rings.append([p+w*(axis*cos(i*2*pi/n)+v*sin(i*2*pi/n)) for i in range(n)])
    skin(rings,c,True)
def jewel(x,h,z,s,w,d,t,c):
    skin([[(x+s*t*k,h+d*r*cos(i*pi/4),z+w*r*sin(i*pi/4)) for i in range(8)] for k,r in [(0,.82),(.44,1),(1,.54)]],c)
def bow():
    group('RedSilk')
    roundY([(0,h,0,w,w*1.04) for h,w in [(-.097,.019),(-.074,.018),(0,.0165),(.074,.018),(.097,.019)]],11)
    # A single three-dimensional silk helix around the balanced grip.
    wrap=[]
    for i in range(133):
        t=i/132;h=-.086+.172*t;a=22*pi*t;r=.018+.002*abs(h/.086)
        wrap.append([(rad*cos(a),h+shift,rad*sin(a)) for rad,shift in [(r-.005,-.006),(r+.001,-.0069),(r+.002,.0036),(r-.004,.006)]])
    skin(wrap,lambda j,i:[11,12,4,11][i],True)
    # Horn cross-section and reverse sweep derived from our 08 concept. 
    profile=[(.083,.0,.017,.021),(.113,.002,.022,.03),(.15,.009,.022,.036),(.18,.013,.020,.034),
      (.21,.014,.019,.032),(.25,.011,.018,.029),(.29,.003,.017,.028),(.335,-.012,.016,.027),
      (.38,-.032,.015,.026),(.42,-.054,.014,.024),(.46,-.081,.014,.023),(.5,-.106,.013,.022),
      (.54,-.131,.013,.021),(.57,-.148,.013,.02),(.60,-.159,.013,.019),
      (.625,-.164,.013,.018),(.65,-.164,.012,.016),(.668,-.161,.012,.014),(.678,-.151,.009,.008),(.683,-.147,.009,.008),
      (.693,-.144,.012,.016),(.705,-.134,.009,.012),(.715,-.121,.001,.001)]
    def curve(h):
        for a,b in zip(profile,profile[1:]):
            if h<=b[0]:return [A+(B-A)*(h-a[0])/(b[0]-a[0]) for A,B in zip(a,b)][1:]
    for s in [-1,1]:
        nm='Upper' if s>0 else 'Lower'
        group(nm+'Horn')
        def color(j,i):
            if j>=19:return 6 if i%5==0 else 5
            if i in [2,7]:return 3
            if i in [1,6]:return 1
            return 8
        roundY([(0,s*h,z,w,d) for h,z,w,d in profile],color,10)
        group(nm+'Ferrules')
        for a,b,k,col in [(.084,.099,.006,6),(.098,.17,.003,4),(.103,.112,.005,6),(.16,.168,.006,6),(.174,.18,.003,5),(.51,.526,.003,11),(.5,.507,.004,6),(.521,.529,.004,6),(.654,.664,.003,5),(.676,.684,.002,11)]:
            rows=[]
            for t,f in [(0,.2),(.2,1),(.8,1),(1,.2)]:
                h=a+(b-a)*t;z,w,d=curve(h);rows.append((0,s*h,z,w+k*f,d+k*f))
            roundY(rows,col,10)
        group(nm+'CloudInlay')
        for side in [-1,1]:
            def inlay(P,rs,col):
                points=[]
                for h,offset in P:
                    z,w,d=curve(h)
                    points.append((side*(w*(1-abs(offset)*.17)),s*h,z+d*offset))
                wire(points,rs,col,4)
            inlay([(.158,.0),(.183,-.45),(.204,-.43),(.223,.0),(.239,.38),(.253,.46),(.27,.26),(.275,-.11),(.264,-.29),(.255,-.05)],
                [.001,.006,.005,.004,.0037,.003,.0026,.002,.0027,.0015],6)
            inlay([(.204,.0),(.219,.48),(.207,.59),(.198,.35),(.204,.12)],[.002,.003,.002,.0024,.001],5)
            inlay([(.221,.09),(.246,-.63),(.292,-.63),(.341,.11),(.381,.48),(.428,.13),(.483,-.51)],
                [.001,.0035,.0035,.003,.002,.0016,.0003],6)
            inlay([(.320,-.12),(.344,-.46),(.378,-.45),(.39,-.16)],[.001,.003,.002,.0004],5)
            jewel(.021*side,.137*s,.006,side,.024,.028,.01,6)
            jewel(.028*side,.137*s,.006,side,.015,.021,.008,10)
            inlay([(.535,-.28),(.572,.32),(.601,.37),(.64,-.37)],[.0003,.003,.002,.0004],6)
def arrow(stow=None):
    # Slot for the string, striped goose vanes, lacquer furring, socket and bevelled head.
    inbag=stow is not None
    def point(x,y,z):
        if not inbag:return Vec((x,y,z))
        X,D,L,rx,rz=stow
        return Vec((X+x-rx*z,L-z,D+y-rz*z))
    def tube(profile,c,n=8):
        skin([[point(r*cos(i*2*pi/n),r*sin(i*2*pi/n),z) for i in range(n)] for z,r in profile],c,True)
    if not inbag:group('Shaft')
    tube([(.012,.0088),(.24,.0081),(.765,.0079)],3,6 if inbag else 9)
    if not inbag:group('HornNock')
    tube([(.012,.0115),(.021,.011),(.029,.0095),(.036,.0092)],lambda j,i:[15,4,6][j])
    for s in [-1,1]:
        skin([[point(s*(x+a),y,z) for x,y in [(-.003,-.005),(.002,-.008),(.004,0),(.002,.008),(-.003,.005)]]
              for z,a in [(0,.008),(.014,.005)]],15)
    if not inbag:group('GooseVaning')
    for i in range(3):
        angle=i*pi*2/3+.6
        rings=[]
        for z,w in [(.04,.009),(.05,.027),(.059,.032),(.071,.031),(.079,.03),(.102,.029),(.15,.023),(.178,.014),(.192,.008)]:
            a=angle+(z-.04)*1.2
            rings.append([point(v*cos(a)-u*sin(a),u*cos(a)+v*sin(a),z) for v,u in [(.006,-.0027),(w,-.0006),(w,.0006),(.006,.0027)]])
        skin(rings,lambda j,k:([11,12,15,8,15,15,15,6][j] if k!=1 else 3))
    for z in [.036,.193]:
        tube([(z,.0097),(z+.008,.010),(z+.013,.0086)],lambda j,i:[12,6][j])
    if inbag:
        tube([(.739,.009),(.76,.011),(.78,.012),(.857,.001)],13,5)
        return
    group('BronzeSocket')
    tube([(.712,.009),(.731,.0125),(.742,.012),(.754,.0135),(.766,.012),(.777,.011)],lambda j,i:[11,6,4,6,13][j],9)
    group('SteelLeaf')
    # Offset vanes to reveal a hollow-ground ridge.
    rings=[]
    for z,w,d in [(.751,.011,.008),(.758,.036,.0075),(.778,.032,.009),(.807,.0225,.006),(.84,.012,.004),(.87,.00023,.00013)]:
        rings.append([point(x*w,y*d,z) for x,y in [(1,0),(.78,.28),(.23,.58),(0,1),(-.23,.58),(-.78,.28),(-1,0),(-.78,-.28),(-.23,-.58),(0,-1),(.23,-.58),(.78,-.28)]])
    skin(rings,lambda j,k:[14,13,14,14,13,14][k%6])
def quiver():
    group('StitchedHide')
    # Hollow tapered shell and interior. A narrow seam under a gold welt closes the cross-section.
    def radius(h):return .068+.027*(h/.62)
    n=18
    def ring(h,r,ratio=.87):
        return [(r*cos(i*2*pi/n),h,r*ratio*sin(i*2*pi/n)) for i in range(n)]
    shell=[ring(.0,.062),ring(.034,radius(.034)),ring(.22,radius(.22)),ring(.59,radius(.59)),
           ring(.62,.095),ring(.62,.0845),ring(.59,.084),ring(.22,.065),ring(.026,.056)]
    skin(shell,lambda j,i:0 if j>=5 else 5 if j==4 else (9 if i in [2,3,4,5,6,11,12,13,14,15] else 1),True)
    group('GildedRims')
    for h,end,d,c in [(.001,.054,.005,4),(.013,.026,.007,6),(.052,.06,.004,6),(.066,.074,.003,5),
                        (.482,.532,.005,11),(.48,.492,.006,6),(.527,.54,.006,6),(.573,.619,.006,5),(.582,.593,.008,4),(.61,.62,.009,6)]:
        # Bands are annular; spare arrows enter the bag through the opening.
        skin([ring(H,radius(H)+w) for H,w in [(h,-.003),(h+.001,d*.9),(end-.001,d),(end,-.003),(end-.0001,-.005),(h+.0001,-.005)]],c,True,loop=True)
    group('VerticalWelts')
    for d in [2,7,11,16]:
        a=d*pi/9
        wire([(radius(h)*cos(a),h,radius(h)*.87*sin(a)) for h in [.026,.617]],.004,5,6)
    group('KingfisherCrest')
    for s in [-1,1]:
        def crest(shape,depth,c):
            path=[]
            for x,h in shape:
                r=radius(h)
                z=(r*r-x*x)**.5*.87
                path.append((x,h,s*(z-.001)))
            wire(path,depth,c,5)
        for m in [-1,1]:
            crest([(0,.066),(.038*m,.124),(.047*m,.218),(.053*m,.29),(.051*m,.38),(.037*m,.436),(0,.488)],
                  [.004,.003,.003,.003,.003,.003,.005],5)
            crest([(0,.18),(.011*m,.228),(.013*m,.267),(.031*m,.298),(.044*m,.336),(.032*m,.372),(.015*m,.373),(.009*m,.352),(.018*m,.344),(.024*m,.353)],
                  [.001,.004,.008,.007,.005,.004,.004,.004,.005,.001],6)
            crest([(0,.109),(.024*m,.152),(.031*m,.192),(.023*m,.228),(.01*m,.249)],[.001,.004,.004,.006,.001],6)
            crest([(.002*m,.381),(.027*m,.4),(.018*m,.432),(0,.455)],[.001,.006,.003,.001],6)
        for h,w,d,c,z,t in [(.308,.03,.043,5,.063,.015),(.308,.019,.03,6,.073,.01),(.308,.0135,.022,12,.08,.011),(.507,.022,.02,6,.079,.009)]:
            skin([[(w*r*cos(i*pi/4),h+d*r*sin(i*pi/4),s*(z+t*u)) for i in range(8)] for u,r in [(0,.8),(.5,1),(1,.55)]],c)
        for h in [.034,.51,.559]:
            for x in [-.049,.049]:
                z=.87*(radius(h)**2-x*x)**.5
                wire([(x,h,s*z*.95),(x,h,s*(z+.01))],.006,6,7)
    group('SaddleStitch')
    for i in [2,7,11,16]:
        a=i*pi/9+(.085 if i in [2,11] else -.085)
        for j in range(15):
            h=.087+j*.026
            path=[(radius(H)*cos(T),H,radius(H)*.87*sin(T)) for H,T in [(h,a),(h+.014,a+.019)]]
            wire(path,.0018,5,4)
    group('StowedArrows')
    for row in [(-.068,.012,.892,-.055,-.003),(.03,.057,.915,.016,.043),(-.012,-.046,.887,.007,-.032),(.078,-.033,.896,.056,-.022)]:
        arrow(row)
def obj(n,data):
    o=B.data.objects.new(n,data)
    B.context.scene.collection.objects.link(o)
    return o
def bake(name,recipe):
    global verts,faces,uvs,smoothing,groups
    verts=[];faces=[];uvs=[];smoothing=[];groups={}
    B.ops.wm.read_factory_settings(use_empty=True)
    B.context.preferences.filepaths.save_version=0
    sc=B.context.scene
    sc.unit_settings.system='METRIC';sc.unit_settings.scale_length=1.
    recipe()
    m=B.data.meshes.new(name);m.from_pydata(verts,[],faces)
    uv=m.uv_layers.new(name='HanxingAtlas')
    for p,coords,s in zip(m.polygons,uvs,smoothing):
        p.use_smooth=s
        for k,x in zip(p.loop_indices,coords):uv.data[k].uv=x
    bm=bmesh.new();bm.from_mesh(m)
    bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces))
    assert all(e.is_manifold and e.is_contiguous for e in bm.edges)
    assert all(f.calc_area()>1e-12 for f in bm.faces)
    bm.to_mesh(m);bm.free();m.update()
    mesh=obj(name,m);m.materials.append(surface())
    for (section,a),b in zip(groups.items(),list(groups.values())[1:]+[len(verts)]):
        mesh.vertex_groups.new(name=section).add(list(range(a,b)),1.,'REPLACE')
    mesh.select_set(True);B.context.view_layer.objects.active=mesh
    B.ops.export_scene.fbx(filepath=str(P/(name+'.fbx')),axis_forward='-Z',axis_up='Y',bake_space_transform=True,
        apply_scale_options='FBX_SCALE_UNITS',use_selection=True,object_types={'MESH'},bake_anim=False,path_mode='RELATIVE')
    print('BAKED',name,len(verts),len(m.loop_triangles),flush=True)
    for tex in B.data.images:
        if tex.source=='FILE':tex.filepath='//'+Path(tex.filepath).name
    for a in B.context.screen.areas:
        if a.type=='VIEW_3D':
            a.spaces.active.region_3d.view_distance=1.64
            a.spaces.active.region_3d.view_location=xyz((0,0 if name=='Bow' else .45 if name=='Quiver' else 0,.435 if name=='Arrow' else 0))
            a.spaces.active.region_3d.view_rotation=Vec((-.9,.4,-.21)).to_track_quat('-Z','Y')
            a.spaces.active.shading.color_type='TEXTURE'
    B.ops.wm.save_as_mainfile(filepath=str(P/(name+'.blend')),relative_remap=False)
if __name__=='__main__':
    atlas()
    for name,recipe in [('Bow',bow),('Arrow',arrow),('Quiver',quiver)]:
        bake(name,recipe)
