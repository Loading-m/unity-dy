"""Fenghuo / Xuantie. Independent goose-quill saber, round shield and red-tasselled infantry pike.
Run in Blender 5. Coordinates in recipe are lateral, up, forward, metres.
"""
import bpy as B, bmesh, random, zlib, struct
from math import pi, sin, cos, exp, atan2
from mathutils import Vector as Vec, Quaternion
from pathlib import Path
P=Path(__file__).resolve().parent
B.context.preferences.filepaths.save_version=0
# Sixteen padded, grain-matched swatches. Shader uses sRGB base + linear metal R, gloss A.
colors='16151b 36221b 653520 543929 603c22 b17a3f f4ca7d f9ebbf 1d2631 364050 257969 6c0f21 d72326 788b9d cddae7 fff8ec'.split()
metal=[.05,.02,.12,.58,.67,.78,.81,.66,.19,.66,.57,.03,.03,.79,.83,.68]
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
            if i in (2,3):
                d=((x+6*(y//10%2))%12-6)**2+((y%10)-5)**2
                v+=.11*(d>20)+.12*grain
            if i in (12,11):v+=.11*sin(1.53*x+.58*y)
            if i in (9,13,14):
                v+=.057*sin(x*.34+1.36*sin(y*.143)+.78*sin(x*.38+y*.08))
                if i==9:v+=.21*grain+.054*cos(x*.52)*sin(y*.49)
            if 4<=i<=7:v+=.056*sin(.2*x+.35*y+sin(.34*y))
            rgb.extend([min(255,round(c*(1+v))) for c in bytes.fromhex(colors[i])]+[255])
            msk.extend([round(metal[i]*255),0,0,round((gloss[i]+.3*v)*255)])
    for n,buf in [('Albedo',rgb),('Metallic',msk)]:
        (P/(n+'.png')).write_bytes(b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('!2I5B',512,512,8,6,0,0,0))+chunk(b'IDAT',zlib.compress(buf,9))+chunk(b'IEND',b''))
def surface():
    mat=B.data.materials.new('Xuantie')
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
def zring(z,rx,ry,n=10,x=0,y=0):
    return [(x+rx*cos(i*2*pi/n),y+ry*sin(i*2*pi/n),z) for i in range(n)]
def shaft(values,col,n=10,r=1.):
    skin([zring(z,w,w*r,n) for z,w in values],col,True)
def band(z,end,w,c,r=1.,n=10):
    shaft([(z,w*.81),(z+.17*(end-z),w),(end-.17*(end-z),w),(end,w*.81)],c,n,r)
def cab(x,y,z,w,h,t,c,n=8):
    skin([zring(z+t*d,r*w,r*h,n,x,y) for d,r in [(0,.83),(.45,1),(1,.52)]],c)
def sheath(z,length,radius,pitch,c=8):
    # Two counter-wound silk braids; channel relief reads through a moving hand.
    count=round(10*length/pitch)
    for direction in [-1,1]:
        rings=[]
        for i in range(count+1):
            t=i/count;a=t*2*pi*length/pitch*direction+.25*pi
            r=radius+.0014*sin(2*a)*direction
            rings.append([(cos(a)*d,1.105*sin(a)*d,z+t*length+w) for d,w in [(r-.005,-.007),(r+.0008,-.006),(r+.001,.006),(r-.005,.008)]])
        skin(rings,lambda j,k:[0,c,9,0][k],True)
def saber():
    group('SilkGrip')
    shaft([(-.174,.023),(-.127,.023),(0,.021),(.126,.022),(.153,.023)],0,10,1.12)
    sheath(-.129,.25,.0235,.067)
    group('RingPommel')
    # Real open-work copper ring; axis through X.
    rings=[]
    for i in range(24):
        t=2*pi*i/24
        rings.append([(.010*cos(p*pi/4),(.041+.011*sin(p*pi/4))*sin(t),-.196+(.041+.011*sin(p*pi/4))*cos(t)) for p in range(8)])
    skin(rings,lambda j,i:6 if j in [4,5,11,12,18,19] else 5,True,True)
    shaft([(-.183,.01),(-.162,.031),(-.144,.032),(-.127,.026)],5,12,1.12)
    for z in [-.157,-.135,.115,.137]:band(z,z+.011,.029,6,1.15,12)
    band(.118,.157,.027,4,1.18)
    group('WingGuard')
    skin([zring(z,x,h,16) for z,x,h in [(.137,.034,.057),(.143,.047,.097),(.15,.048,.106),(.161,.048,.106),(.165,.042,.093),(.166,.04,.055)]],
         lambda j,i:[4,6,5,6,4][j],True)
    for i in range(12):
        a=i*pi/6.
        cab(.039*cos(a),.086*sin(a),.16,.0045,.006,.008,7,6)
    group('ForgedBlade')
    # Single cutting bevel on local -Y, paired wide fuller strakes near the unsharpened back.
    rings=[]
    for z,y,w,d in [(.1889,0,.044,.011),(.238,-.001,.046,.0107),(.316,-.005,.047,.0105),
        (.516,-.013,.048,.0098),(.659,-.019,.0485,.009),(.75,-.022,.048,.008),
        (.833,-.024,.047,.0077),(.922,-.023,.044,.0073),(.961,-.022,.038,.006),(.995,-.018,.029,.0045),
        (1.022,-.011,.018,.003),(1.041,-.005,.009,.0019),(1.056,.0,.00022,.00013)]:
        outline=[(.04,-1),(.83,-.65),(.99,.08),(1,.29),(.62,.38),(.62,.55),(.98,.64),(.98,.88),(.62,1)]
        rings.append([(d*x,y+w*k,z) for x,k in outline]+[(-d*x,y+w*k,z) for x,k in reversed(outline)])
    skin(rings,lambda j,i:[15,14,14,13,9,13,14,13,13,13,14,13,9,13,14,14,15,15][i])
    group('PairedPhoenix')
    skin([zring(z,x,w,12) for z,x,w in [(.159,.033,.057),(.179,.032,.058),(.202,.027,.053),(.225,.017,.043)]],lambda j,i:[4,6,5][j],True)
    for side in [-1,1]:
        for hand in [-1,1]:
            def flame(path,r,c,n=5):wire([(x*side,y*hand,z) for x,y,z in path],r,c,n)
            flame([(.014,.061,.161),(.022,.046,.197),(.019,.05,.224),(.013,.043,.244),(.011,.037,.281),(.01,.048,.299)],
                  [.004,.01,.012,.009,.005,.0005],6)
            flame([(.017,.022,.214),(.02,.036,.226),(.016,.034,.242),(.011,.02,.251),(.01,.016,.241)],[.001,.007,.006,.004,.002],5)
            flame([(.027,.038,.173),(.028,.029,.193),(.024,.018,.214),(.017,.011,.243),(.011,0,.27)],[.001,.0055,.005,.0035,.0004],6)
        jewel(side*.023,0,.197,side,.024,.021,.014,6)
        jewel(side*.034,0,.197,side,.014,.012,.008,10)
        # A raised gilt thread emphasizes the blade root in the long shot.
        wire([(side*x,y,z) for x,y,z in [(.019,.038,.192),(.012,.034,.236),(.010,.031,.32),(.009,.027,.41),(.0088,.026,.475)]],
             [.002,.0028,.002,.001,.0003],6,4)
def pike():
    group('LacqueredAsh')
    shaft([(-.88,.022),(-.72,.022),(-.28,.023),(0,.023),(.32,.022),(.445,.021),(.55,.021),(.87,.0205),(1.49,.0195),(1.75,.019)],8,10)
    group('RearFerrule')
    shaft([(-.95,.00045),(-.884,.0265),(-.872,.022),(-.851,.023)],lambda j,i:[13,14,5][j],8)
    group('BronzeBindings')
    for z in [-.864,-.34,.744,1.4]:
        shaft([(z,.027),(z+.019,.028),(z+.056,.027),(z+.086,.027)],lambda j,i:[4,5,4][j])
        for v in [z+.002,z+.07]:band(v,v+.014,.031,6)
        for i in range(6):
            t=i*pi/3
            path=[(.027*cos(a),.027*sin(a),z+h) for a,h in [(t,.015),(t+.52,.042),(t+1.047,.015)]]
            wire(path,.0029,6,4)
    group('SilkLocks')
    # Layered silk locks, fuller at their knots, tapered at the ends.
    random.seed(112)
    for i in range(22):
        a=i*pi/11;L=random.uniform(.215,.327)
        points=[]
        for j in range(8):
            t=j/7
            r=(.019+.051*(1-exp(-4.1*t))+.018*sin(t*4+i*.35)+.024*t**6)
            b=a+.18*sin(6*t+.4*i)
            points.append((r*cos(b),r*sin(b)-.041*t*t,1.51-L*t))
        wire(points,[.009,.017,.02,.018,.017,.013,.009,.0006],lambda j,k:[11,12,12,11,12][(k+i)%5],5)
        if i%3==1:
            wire([(x*1.15,y*1.14,z-.018*(j/7)**3) for j,(x,y,z) in enumerate(points)],[.006,.008,.008,.005,.004,.003,.003,.0004],12,4)
    group('DragonSocket')
    shaft([(1.46,.031),(1.491,.039),(1.513,.038),(1.563,.034),(1.61,.04),(1.65,.046),(1.68,.041),(1.732,.026),(1.78,.023)],lambda j,i:[4,6,4,5,4,5,6,13][j],12)
    for v in [1.482,1.516,1.552,1.676]:
        band(v,v+.017,.043 if v!=1.676 else .047,6)
    for side in [-1,1]:
        for hand in [-1,1]:
            def arc(path,r,c):wire([(x*hand,y*side,z) for x,y,z in path],r,c,5)
            arc([(.082,.013,1.504),(.062,.017,1.554),(.044,.025,1.617),(.026,.029,1.657),(.047,.022,1.698),(.057,.015,1.736),(.048,.01,1.771),(.024,.008,1.757)],
                [.001,.009,.016,.015,.013,.009,.006,.001],6)
            arc([(.019,.03,1.58),(.014,.035,1.627),(.029,.042,1.655),(.035,.031,1.683),(.025,.028,1.701)],[.001,.008,.007,.005,.001],6)
            for k in range(3):
                h=1.655-k*.034
                arc([(.021,.026,h),(.048,.016,h-.025),(.061,.003,h-.052),(.091,.0,h-.079)],[.004,.012,.01,.0004],5 if k==1 else 6)
        skin([[ (.026*r*cos(i*pi/4),side*h,1.646+.047*r*sin(i*pi/4)) for i in range(8)] for r,h in [(.7,.031),(1,.044),(.78,.052)]],6)
        skin([[ (.018*r*cos(i*pi/4),side*h,1.646+.033*r*sin(i*pi/4)) for i in range(8)] for r,h in [(.82,.048),(1,.053),(.5,.065)]],10)
    group('LeafPoint')
    rings=[]
    outline=[(1,0),(.77,.26),(.28,.64),(.115,.47),(0,1),(-.115,.47),(-.28,.64),(-.77,.26)]
    for z,w,d in [(1.713,.021,.018),(1.76,.027,.019),(1.798,.037,.02),(1.821,.058,.0195),(1.866,.049,.018),(1.945,.042,.017),(2.042,.037,.014),(2.11,.029,.0115),(2.16,.019,.008),(2.198,.011,.005),(2.23,.00025,.00018)]:
        rings.append([(w*x,d*y,z) for x,y in outline]+[(-w*x,-d*y,z) for x,y in outline])
    skin(rings,lambda j,i:[15,14,9,13,13,9,14,15][i%8])
def shield():
    # Circular lamellar backing. The model origin and rear grip pass through the palm.
    group('IronwoodBody')
    N=40
    skin([zring(z,r,r,N) for z,r in [(.029,.352),(.035,.357),(.047,.355),(.052,.33),(.073,.248),(.083,.175),(.1,.117)]],
         lambda j,i:[1,2,4,9,9,8][j],True)
    def hoop(profile,col,n=N):
        skin([zring(z,r,r,n) for r,z in profile],col,True,True)
    group('GildedRim')
    hoop([(.301,.046),(.308,.026),(.354,.021),(.364,.031),(.364,.053),(.356,.065),(.314,.069),(.309,.066)],lambda j,i:[3,5,6,4,6,5,6,4][j])
    hoop([(.301,.051),(.307,.047),(.317,.061),(.312,.073),(.304,.073)],6)
    hoop([(.349,.057),(.358,.055),(.358,.064),(.352,.069)],6)
    group('Scrolls')
    for i in range(16):
        t=i*pi/8
        def ray(r,a,z):return (r*cos(t+a),r*sin(t+a),z)
        x,y,d=ray(.332,0,.06)
        cab(x,y,d,.011,.011,.017,6,6)
        # Raised continuous meander motif.
        wire([ray(r,a*.001,.066) for a,r in [(90,.318),(257,.318),(257,.346),(115,.346),(115,.331),(205,.331),(205,.337)]],
             .0033,3,4)
        if i%2:continue
        skin([[ray(r,sign*tau,z) for sign,z in [(-1,d-.008),(-1,d+.003),(1,d+.003),(1,d-.008)]]
             for r,tau,d in [(.168,.224,.089),(.203,.099,.084),(.24,.063,.077),(.275,.063,.07),(.303,.115,.064)]],5)
        path=[ray(r,0,d) for r,d in [(.181,.094),(.245,.079),(.305,.067)]]
        wire(path,[.002,.005,.002],6,4)
        for r,d in [(.206,.078),(.287,.062)]:
            x,y,z=ray(r,0,d);cab(x,y,z,.007,.007,.014,7,6)
    group('TaotieBoss')
    hoop([(.169,.074),(.19,.073),(.19,.088),(.184,.096),(.174,.096),(.166,.086)],6,32)
    # Basin, forehead and jaw.
    skin([zring(h,w,d,22,0,y) for h,w,d,y in [(.081,.159,.157,0),(.111,.142,.139,.002),(.137,.091,.108,.008)]],8,True)
    skin([zring(h,w,d,16,0,y) for h,w,d,y in [(.101,.108,.088,.038),(.13,.09,.063,.067),(.156,.064,.047,.061),(.168,.03,.035,.06)]],5,True)
    skin([zring(h,w,d,14,0,y) for h,w,d,y in [(.103,.096,.063,-.062),(.14,.082,.055,-.063),(.153,.06,.044,-.065)]],0,True)
    for s in [-1,1]:
        def strand(path,r,c,n=6):wire([(x*s,y,z) for x,y,z in path],r,c,n)
        # Crown flames and horn roots.
        strand([(.052,.074,.123),(.089,.095,.137),(.107,.119,.145),(.113,.141,.15),(.109,.163,.16)], [.029,.024,.017,.009,.0004],6,8)
        strand([(.0,.081,.155),(.018,.104,.141),(.034,.114,.122),(.025,.134,.12),(.008,.129,.116),(.016,.118,.121)], [.003,.011,.008,.007,.006,.001],6,5)
        # Ear and scalloped cheek fins.
        strand([(.074,.035,.133),(.112,.059,.134),(.139,.066,.137),(.157,.087,.145)],[.019,.021,.012,.0005],6)
        for k in range(3):
            a=-.042*k
            strand([(.088,.018+a,.113),(.135-.01*k,.025+a,.12),(.147-.012*k,.008+a,.123),(.131-.011*k,-.011+a,.131),(.122-.010*k,-.001+a,.14)],
                [.008,.016,.01,.008,.001],5)
        # Hooded amber eyes, pointy heavy brows.
        cab(.052*s,.029,.127,.048,.033,.039,0)
        cab(.05*s,.022,.152,.024,.019,.022,6)
        cab(.047*s,.02,.168,.009,.013,.01,11,6)
        cab(.046*s,.024,.175,.004,.004,.006,7,5)
        strand([(.004,.031,.163),(.02,.044,.169),(.056,.05,.168),(.089,.063,.156),(.097,.075,.152),(.086,.082,.153),(.078,.072,.159)],
            [.005,.018,.021,.014,.01,.008,.002],6,7)
        strand([(.025,.012,.16),(.054,.006,.159),(.076,.013,.142),(.103,.031,.132)],[.006,.005,.008,.001],6)
        # Broad cheekbones, nose scroll and beard.
        strand([(.017,-.014,.151),(.057,-.015,.15),(.091,-.003,.14),(.107,-.024,.142),(.079,-.059,.136),(.055,-.091,.13)],
            [.012,.026,.029,.018,.013,.005],5,8)
        strand([(.0,-.05,.178),(.029,-.039,.183),(.053,-.03,.176),(.084,-.029,.158),(.095,-.047,.154),(.11,-.054,.156)],
            [.01,.011,.009,.006,.005,.0003],6)
        strand([(.004,-.102,.144),(.042,-.098,.14),(.058,-.075,.138),(.076,-.06,.143),(.086,-.064,.149)],
            [.013,.014,.014,.008,.002],6,7)
        strand([(.012,-.097,.126),(.037,-.111,.132),(.028,-.136,.124),(.007,-.143,.12),(0,-.156,.102)],
            [.003,.011,.008,.005,.001],5,6)
        # Flared fangs.
        strand([(.055,-.034,.159),(.057,-.056,.171),(.048,-.081,.179)], [.013,.01,.0005],7,7)
        strand([(.035,-.099,.15),(.035,-.084,.159),(.04,-.073,.161)],[.009,.007,.0004],7,6)
        for k in range(2):
            x=.011+k*.017
            strand([(x,-.033,.16),(x,-.057,.163)],[.011,.008],6,5)
    cab(0,.074,.164,.019,.025,.009,6)
    cab(0,.074,.171,.012,.017,.012,10)
    skin([zring(h,w,d,12,0,y) for h,w,d,y in [(.132,.021,.055,.016),(.165,.022,.054,.016),(.184,.041,.019,-.018),(.196,.023,.013,-.017)]],5,True)
    for s in [-1,1]:
        cab(s*.021,-.022,.181,.009,.006,.012,3,6)
    group('BackGrip')
    roundY([(0,y,0,.019,.019) for y in [-.118,0,.118]],1)
    for s in [-1,1]:
        cab(0,.109*s,.017,.045,.035,.018,4)
        wire([(0,.102*s,0),(0,.107*s,.031)],.021,5,10)
        for k in [-1,1]:wire([(.031*k,.111*s,.018),(.031*k,.111*s,.008)],.006,6,6)
        roundY([(0,y*s,0,.022,.022) for y in [.078,.095]],6)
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
    uv=m.uv_layers.new(name='XuantieAtlas')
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
            a.spaces.active.region_3d.view_distance=3.2 if name=='Pike' else 1.34
            a.spaces.active.region_3d.view_location=xyz((0,0,.4 if name=='Saber' else .64 if name=='Pike' else 0))
            a.spaces.active.region_3d.view_rotation=Vec((.3,.9,-.21) if name=='Shield' else (-.9,.4,-.21)).to_track_quat('-Z','Y')
            a.spaces.active.shading.color_type='TEXTURE'
    B.ops.wm.save_as_mainfile(filepath=str(P/(name+'.blend')),relative_remap=False)
if __name__=='__main__':
    atlas()
    for name,recipe in [('Saber',saber),('Shield',shield),('Pike',pike)]:
        bake(name,recipe)
