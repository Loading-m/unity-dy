"""Blender -b -P battlefields.py. Static set dressing for four connected battlefields.
X across the road, Y along it, Z up. Export swaps Y/Z and reverses winding.
Retain the gameplay grade at .6 m and keep all major props outside the walkable area.
"""
import bpy, ast, random, struct
from pathlib import Path
from math import sin, cos, pi, sqrt, atan2
from mathutils import Vector
base=Path(__file__).resolve().parent
out=base/'Maps'
out.mkdir(exist_ok=True)
# Read only the geometry helpers, never execute pass.py's old set.
source=ast.parse((base/'pass.py').read_text())
source.body=[f for f in source.body if isinstance(f,ast.FunctionDef) and f.name in {'face','beam','drum','box'}]
exec(compile(source,'pass.py','exec'))
bpy.ops.wm.read_factory_settings(use_empty=True)
groups={}
R=random.uniform
pick=random.choice
random.seed(67813)
# Material IDs are shared by Blender and Unity. Hard-surface shading is selected by mode.
palette=('9b8267 756e63 817366 4f392a 743e30 967344 343b3c 4a4b47 395755 605345 '
         'b04e23 575958 666341 414c36 814638 393532 625246 907858 82786a 664a34 '
         '72604d 756342 897549 927347 523f31 49392c 352e29 2e251e 603229 56605a '
         '646251 696359 9b8970 68625a 79613d 875a36 364642 b0a080 442f26 98896e '
         'a18765 655c50 333434 938575 4b4938 4f3c2c 736251 302f2e 706950 766346').split()
modes=[0,1,1,3,4,5,6,6,8,3,10,11,12,12,4,13,15,14,16,3,3,12,12,12,3,3,3,3,4,5,5,7,7,7,5,5,5,7,3,2,0,11,11,1,12,3,15,6,12,12]
def save(name,label):
    scene=bpy.context.scene if not bpy.context.scene.objects else bpy.data.scenes.new(label)
    scene.name=label
    scene.use_fake_user=True
    count=0
    with open(out/(name+'.bin'),'wb') as stream:
        stream.write(struct.pack('<i',len(groups)))
        for c,(vs,fs) in sorted(groups.items()):
            mesh=bpy.data.meshes.new('%s-%02d'%(name,c))
            mesh.from_pydata(vs,[],fs)
            mesh.update()
            obj=bpy.data.objects.new(mesh.name,mesh)
            scene.collection.objects.link(obj)
            color=bytes.fromhex(palette[c])
            mat=bpy.data.materials.new('%02d-%s'%(c,palette[c]))
            mat.diffuse_color=tuple((k/255)**2.2 for k in color)+(1,)
            mesh.materials.append(mat)
            mesh.calc_loop_triangles()
            stream.write(struct.pack('<ii3Bii',c,modes[c],*color,len(vs),len(mesh.loop_triangles)))
            for x,y,h in vs:stream.write(struct.pack('<fff',x,h,y))
            for tri in mesh.loop_triangles:stream.write(struct.pack('<iii',*tri.vertices[::-1]))
            count+=len(mesh.loop_triangles)
    groups.clear()
    print('[Stage Art]',name,count,'triangles')
    return scene
def block(c,x,y,z,w,d,h,a=0,tilt=0):
    # Yaw around Z with individual boards pitched along their length.
    ux=Vector((cos(a)*cos(tilt),sin(a)*cos(tilt),sin(tilt)))
    uy=Vector((-sin(a),cos(a),0))
    uz=ux.cross(uy)
    center=Vector((x,y,z))
    p=[tuple(center+ux*(i*w*.5)+uy*(j*d*.5)+uz*(k*h*.5))
       for k in (-1,1) for i,j in ((-1,-1),(1,-1),(1,1),(-1,1))]
    for ring in ((3,2,1,0),(4,5,6,7),(0,1,5,4),(1,2,6,5),(2,3,7,6),(3,0,4,7)):
        face(c,*(p[t] for t in ring))
def strap(c,p,q,width,depth):
    a,b=Vector(p),Vector(q);u=b-a
    block(c,*((a+b)*.5),u.length,width,depth,atan2(u.y,u.x),atan2(u.z,sqrt(u.x**2+u.y**2)))
def line(c,points,r,n=5):
    for a,b in zip(points,points[1:]):beam(c,a,b,r,n=n)
def slant(c,x,y,z,w,d,h,shrink=.31):
    a,b=w/2,d/2
    planes=[]
    for f in (0,1):
        planes.append([(x+i*(a-shrink*f),y+j*(b-shrink*f),z+h*f)
                       for i,j in ((-1,-1),(1,-1),(1,1),(-1,1))])
    face(c,*planes[1])
    for j in range(4):face(c,planes[0][j-1],planes[0][j],planes[1][j],planes[1][j-1])
def fieldstone(x,y,z,w,d,h,c=None):
    # Rounded, chipped outline with a low chamfer instead of perfect cuboids.
    a=w/2;b=d/2
    v=R(.09,.29)
    rim=[(-1+v,-1),(.63+v,-1),(1,-.68),(1,.56+v),(.93-v,1),(-.59-v,1),(-1,.66),(-1,-.79)]
    if c is None:c=pick((31,31,32,33,41))
    for f,s in ((0,1),(.81,1),(1,.88)):
        top=[(x+u*a*s,y+v*b*s,z+h*f) for u,v in rim]
        if f:
            for j in range(8):face(c,old[j-1],old[j],top[j],top[j-1])
        old=top
    face(c,*top)
def verdure(x,y,z,k=1,burnt=False):
    for i in range(12):
        u=R(0,6.283);r=R(0,.16)*k
        px=x+cos(u)*r;py=y+sin(u)*r
        d=R(.015,.039)*k
        L=R(.07,.36)*k
        tip=(px+cos(u)*L*.84,py+sin(u)*L*.84,z+L)
        c=pick((26,24,21)) if burnt else pick((44,48,49,21,22,44))
        face(c,(px-d*sin(u),py+d*cos(u),z-.01),(px+d*sin(u),py-d*cos(u),z-.01),tip)
def scatter(x,y,w,d,k=1,n=15,base=.6):
    for i in range(n):
        px=x+R(-w,w);py=y+R(-d,d);r=R(.04,.21)*k
        drum(pick((31,32,33,41,42,45)),px,py,base-.008,r,r*R(.57,1.65),r*R(.2,.61),.51,5,i)
    for i in range(n//4):
        verdure(x+R(-w,w),y+R(-d,d),base,R(.55,1.5)*k)
def stake(x,y,z,h,lean=0,c=3):
    x1=x+lean
    beam(c,(x,y,z),(x1,y,z+h),.104,.091,8)
    beam(20,(x1,y,z+h),(x1+lean*.17,y+.016,z+h+.241),.094,.014,8)
def binding(x,y,z,r=.12):
    for k in range(3):drum(22,x,y,z+.042*k,r*2.26,r*2.26,.039,1,9)
def thorn(x,y,z=.6,k=1):
    for d in (-1,1):
        beam(19,(x+d*.55*k,y,z),(x-d*.64*k,y,z+1.45*k),.092*k,n=8)
        beam(20,(x-d*.64*k,y,z+1.45*k),(x-d*.83*k,y,z+1.68*k),.095*k,.007*k,7)
    for u in range(3):beam(21,(x-.22*k,y-.10*k,z+(.63+.049*u)*k),(x+.22*k,y+.1*k,z+(.63+.049*u)*k),.026*k,n=4)
def palisade(x,y,z,length):
    steps=max(1,int(length/.24))
    for j in range(steps):
        u=y+j*length/steps
        stake(x,u,z,R(1.26,1.84),R(-.14,.14),pick((3,19,38,45)))
    for h in (.5,1.13):
        beam(24,(x-.13,y,z+h),(x-.13,y+length,z+h),.087,n=6)
def wheel(x,y,z,r=.66,tilt=0):
    def p(a,t=1,w=0):
        v=sin(a)*r*t
        return (x+w*cos(tilt)+v*sin(tilt),y+r*cos(a)*t,z+v*cos(tilt)-w*sin(tilt))
    for t,c,d in [(1,15,.031),(.908,19,.061)]:
        line(c,[p(i*pi/13,t) for i in range(27)],d,6)
    for i in range(14):
        beam(45,p(0,0),p(i*pi/7,.937),.034,.025,5)
    beam(3,p(0,0,-.17),p(0,0,.16),.145,.115,10)
    beam(15,p(0,0,.13),p(0,0,.19),.102,.097,10)
def wreck(x,y,variant=0):
    # Within a two-metre navigation obstacle. Axle, iron tyre, exposed spokes,
    # broken shafts, collapsed bed, earth and small coals in the sheltered lee.
    for s in (-1,1):
        wheel(x+s*.84,y+.18,1.27 if s==1 else 1.09,.653,.12 if s==1 else -.73)
        block(38,x+s*.68,y-.31,1.04,.17,2.59,.16)
    beam(27,(x-1.09,y+.18,1.23),(x+1.09,y+.18,1.23),.094)
    for j in range(9):
        block(pick((27,26,25)),x,y-.88+j*.26,1.15+j*.023,1.31,.24,.096,0,.17)
    for s in (-1,1):
        for j in range(4):
            block(27,x+s*.62,y+.16,1.31+.165*j,.088,2.15-.21*j,.15,s*.13,.1)
        for off in (-.78,.9):
            beam(26,(x+s*.67,y+off,1.08),(x+s*.60,y+off+R(-.15,.15),R(1.74,2.28)),.084,.063,6)
    for j in range(16):
        block(pick((26,27,27,38)),x+R(-.3,.3),y+R(-.44,.59),1.48+.027*j,R(.47,1.63),.16,.13,R(0,3),R(-.66,.66))
    for j in range(17):
        drum(10,x+R(-.41,.37),y+R(-.43,.47),1.56+j*.017,.087,.16,.046,.6,6)
    if variant:wheel(x+1.14,y-1,.67,.47,1.5)
    for i in range(16):
        a=R(0,2*pi);d=R(1.23,1.77)
        block(pick((38,27,24,19)),x+d*cos(a),y+d*sin(a),.661,R(.28,.89),.087,.082,a+pi/2,.04)
    scatter(x,y,1.08,1.07,.94,28)
def brush(x,y,z,h,dead=False):
    # Split trunks, tapering twigs and small overlapping leaf sprays. Silhouettes
    # stay irregular from overhead as well as from the low, over-saddle camera.
    root=Vector((x,y,z))
    bend=root+Vector((R(-.06,.06),R(-.06,.06),.37))*h
    beam(26,root,bend,.045*h,.028*h,8)
    for i in range(7):
        a=i*2.43
        mid=bend+Vector((cos(a)*.15,sin(a)*.15,R(.11,.43)))*h
        beam(25,bend,mid,.021*h,.011*h,6)
        for b in (-.61,.57):
            q=mid+Vector((cos(a+b)*.18,sin(a+b)*.18,R(.052,.19)))*h
            beam(24,mid,q,.012*h,.0041*h,5)
            for k in (-1,1):
                u=a+b+k*.58
                tip=q+Vector((cos(u)*.107,sin(u)*.107,R(.047,.15)))*h
                beam(25,q,tip,.0055*h,.0005*h,4)
                if dead:continue
                c=pick((12,13,21,44,13))
                for j in range(9):
                    direction=Vector((cos(u+j*2.23),sin(u+j*2.23),R(-.49,.77)))
                    radius=R(.041,.101)*h
                    pos=tip+direction*(.73*radius)-Vector((0,0,j*.007*h))
                    w=Vector((direction.y,-direction.x,R(-.55,.55)))*radius
                    v=direction*radius
                    face(c,pos-v*.72,pos-w,pos+v,pos+w)
                    for k in range(3):
                        k0=pos+w*R(-.9,.9)+v*R(-.26,.77)
                        face(pick((c,12,13,44,22)),k0,k0+w*.35,k0+v*.66)
def crag(x,y,z,w,d,h,a,c):
    # Folded flanks with a receding saddle, instead of isolated flat-topped cones.
    n=13
    drift=R(-.37,.37)
    erode=[R(.66,1.23) for i in range(n)]
    for j,(k,f) in enumerate(((0,.72),(.43,.59),(.71,.44),(.91,.25),(1,.086))):
        now=[]
        for i in range(n):
            q=2*pi*i/n+a
            t=f*erode[i]*R(.73,1.15)
            now.append((x+drift*k*w+w*t*cos(q),y+d*t*sin(q),z+h*k*R(.93,1.04)))
        if j:
            for i in range(n):
                face(c,old[i-1],old[i],now[i])
                face(pick((c,c,11,41)),old[i-1],now[i],now[i-1])
        old=now
    face(c,*now)
def hills(cy=0):
    # Layered river cliffs kept clear of the approach and the central road.
    for side in (-1,1):
        for i in range(44):
            x=side*R(38,76);y=cy+R(-38,38)
            z=R(4,19)+max(0,abs(x)-47)*.52
            crag(x,y,-9,R(18,30),R(16,24),z,i,pick((11,41,42)))
            if i%4==0 and abs(x)<53:brush(x,y,z*.68-9.5,R(3,5))


def roof(x,y,z,w,d,rise=None,broken=0):
    """Shallow straight hipped roof, exposed rafter ends, lapped grey tile caps.
    End ridges stop at the eaves. There are no later palace finials."""
    rise=rise or d*.225
    def point(a,u,s):
        return (x+a*(w*.5-u*d*.347),y+d*.5*s*(1-u),z+rise*(.87*u+.13*u*u)+.085*a**6*(1-u))
    n=max(12,int(w/.246))
    for s in (-1,1):
        box(24,x,y+s*(d*.5-.14),z-.23,w*.995,.21,.21)
        for j in range(n):
            a=j*2/n-1;b=(j+1)*2/n-1
            loss=(broken and s==-1 and .41<a<.76 and R(0,1)>.32)
            uv=[R(.18,.34) if loss else 0,.36,.72,1]
            for f,g in zip(uv,uv[1:]):
                vs=[point(a,f,s),point(a,g,s),point(b,g,s),point(b,f,s)]
                c=pick((6,6,6,7,47))
                face(c,*(vs if s==1 else vs[::-1]))
                # Raised rows meet straight ridges at each return.
                if j%2==0 or d>6:beam(c,vs[0],vs[1],.055,.051,5)
            if not loss and (j%2==0 or d>6):
                xx,yy,zz=point(a,0,s)
                beam(47,(xx,yy,zz),(xx,yy+s*.065,zz),.079,.074,8)
            if j%2==0:
                a1=point(a,0,s)
                box(19,a1[0],a1[1]-.42*s,z-.165,.146,1.04,.147)
    for sx in (-1,1):
        for s in (-1,1):
            pts=[point(sx,v,s) for v in (0,.36,.72,1)]
            line(47,pts,.094,8)
            for j in range(3):face(6,pts[j],pts[j+1],(x+sx*(w*.5-.35*d),y,z+.08))
        box(3,x+sx*(w*.5-.15),y,z-.24,.24,d-.16,.26)
        # Filled hip end (lower slope in smaller outbuildings).
        mid=(x+sx*(w*.5),y,z+.062)
        for s in (-1,1):face(6,mid,point(sx,0,s),point(sx,1,s))
    box(47,x,y,z+rise-.036,w-.59*d,.31,.256,.99)
    for sx in (-1,1):
        a=x+sx*(w-.59*d)*.5
        block(6,a,y,z+rise+.131,.42,.3,.2,0,sx*.25)
def bracket(x,y,z,k=1):
    # Inverted bucket at the post, cross arms and projecting bearing blocks.
    box(3,x,y,z,.45*k,.46*k,.29*k,1.48)
    box(19,x,y,z+.27*k,1.49*k,.23*k,.16*k)
    box(24,x,y,z+.29*k,.28*k,1.44*k,.19*k)
    for s in (-1,1):
        block(19,x+s*.584*k,y,z+.327*k,.46*k,.232*k,.17*k,0,s*.36)
        box(3,x+s*.63*k,y,z+.42*k,.316*k,.38*k,.188*k,1.14)
def post(x,y,z,h,r=.235,red=False):
    drum(33,x,y,z,r*3.06,r*3.06,.222,.89,10)
    drum(4 if red else 3,x,y,z+.13,r*2,r*2,h-.11,.92,12)
    for offset in (.23,h-.24):
        drum(15,x,y,z+offset,r*2.07,r*2.07,.131,1,12)
def balustrade(x,y,z,w):
    for j in range(int(w/.46)+1):
        xx=x-w*.5+j*w/int(w/.46)
        box(19,xx,y,z,.086,.13,.84)
    for h in (.34,.77):box(3,x,y,z+h,w+.25,.16,.11)
def hall(x,y,z,w,d,h,spans,high=False,damaged=False):
    half=w*.414;pitch=2*half/spans
    box(26,x,y,z,w*.823,d*.55,h*.89)
    for s in (-1,1):
        yy=y+s*d*.317
        for j in range(spans+1):
            xx=x-half+j*pitch
            post(xx,yy,z,h-.72,.231 if w>11 else .148,high)
            bracket(xx,yy,z+h-.8,.98 if w>11 else .72)
            if j==spans:continue
            u=xx+pitch/2
            box(28 if high else 3,u,yy,z,pitch-.09,.21,h*.24)
            box(39 if j%2==0 else 0,u,yy-s*.216,z+h*.63,pitch,.17,h*.194)
            for v in (.22,.62,.8):box(19,u,yy,z+h*v,pitch,.31,.121)
            if not damaged or j%3:
                for i in range(1,8):
                    box(25,xx+i*pitch/8,yy-s*.126,z+.233*h,.064,.116,h*.427)
                box(3,u,yy-s*.15,z+.45*h,pitch,.104,.073)
            else:
                for i in (1,6):block(26,xx+pitch*i/7,yy,z+.406*h,h*.37,.13,.09,0,1.24)
        box(3,x,yy,z+h-.25,w*.956,.4,.25)
        box(24,x,yy-s*.214,z+h-.652,w*.91,.29,.35)
    for s in (-1,1):
        box(0,x+s*half,y,z,.36,d*.622,h-.39)
    roof(x,y,z+h,w,d,broken=damaged)
def watch(x,y,z,w,high=False):
    # Staggered eaves and restrained timber observation galleries.
    h=3.12 if w>11 else 2.47
    box(24,x,y,z-.08,w*.924,w*.423,.197)
    hall(x,y,z,w,w*.522,h,7 if high else 3,high,not high)
    balustrade(x,y-w*.215,z,w*.906)
    if high:
        hall(x,y,z+h+.95,w*.733,w*.348,2.72,5,True)
def courses(x,y,z,width,h,depth=1):
    # Uneven stone footing below the rammed lifts. Split blocks avoid regular masonry.
    for j in range(h):
        a=x-width*.5;end=x+width*.5
        while a<end-.01:
            b=min(end,a+R(.49,1.43))
            if end-b<.36:b=end
            fieldstone((a+b)*.5,y,z+.29*j,b-a-.012,depth+R(-.06,.036),R(.279,.301),pick((31,31,33,41)))
            a=b
def mantlet(x,y,z=0.6,lean=0):
    for j in range(6):
        u=x+(j-2.5)*.196
        a=R(1.32,1.61)
        block(pick((3,19,24)),u,y,z+a*.49,a,.184,.122,pi/2,pi/2-.19)
    for h in (.42,1.12):box(15,x,y+.192*h-.222,z+h,1.25,.107,.09)
    for s in (-1,1):
        beam(19,(x+s*.4,y+1,z),(x+s*.4,y+.045,z+1.09),.079,n=6)
def stakes(x,y,d):
    # A field barricade held back behind the navigation limits.
    for j in range(d):
        yy=y+j*1.27
        thorn(x,yy,k=R(.84,1.13))
        if j:beam(38,(x,yy-1.37,1.34),(x,yy+.05,1.34),.09,n=7)
def debris(y0,y1,width):
    # Small, flush surface detail. Nothing higher than a boot in the lanes.
    for k in range(int((y1-y0)*5)):
        x=R(-width,width);y=R(y0,y1)
        if min(abs(x),abs(abs(x)-15))<3.12 and abs(y-34)<3.15:continue
        r=R(.029,.112)
        for j in range(3):
            a=R(.016,r)
            drum(pick((9,32,33,41,45)),x+R(-.32,.32),y+R(-.32,.32),.596,a,a*R(.73,1.6),a*.27+.006,.62,5,k)
        if k%4==0:
            block(pick((19,24,25,45)),x,y,.611,R(.088,.33),.022,.018,R(-3,3))
def track(y0,y1,w):
    box(17,0,(y0+y1)*.5,-1.61,w,y1-y0,2.21)
    debris(y0+.3,y1-.3,w/2-.75)
def cliffline(cy):
    for i in range(27):
        x=R(-60,60);y=cy+R(-12,12)
        crag(x,y,-8,23,17,R(12,34),i,pick((11,41,42)))


# 1. Qinglan ford. One broad timber bridge; structural piles continue below the water.
hills(-49)
cliffline(-103)
box(8,0,-41,-3.24,160,141,.65)
box(27,0,-52.5,.17,31.98,43,.29)
for j in range(108):
    y=-74+(j+.5)*43/108
    ends=[-16,-9+R(-.92,.92),-3+R(-1,1),3+R(-.94,.94),10+R(-.87,.87),16]
    for a,b in zip(ends,ends[1:]):
        c=pick((16,16,16,16,46))
        box(c,(a+b)/2,y,.462,b-a-.018,.383,.138)
        if j%2:
            for dx in (a+.121,b-.121):drum(15,dx,y,.6,.063,.063,.008,1,7)
for i in range(11):
    y=-73.66+4.215*i
    box(24,0,y,-.2,32.81,.49,.54)
    for x in (-15.56,-10.21,-4.3,4.3,10.21,15.56):
        drum(24,x,y,-4,.81,.79,4.13,.79,10)
        binding(x,y,-.51,.324)
for side in (-1,1):
    x=15.73*side
    for i in range(23):
        y=-73.88+1.94*i
        drum(3,x,y,-.41,.318,.318,2.39,.79,8)
        binding(x,y,1.32,.146)
        if i==22:continue
        for h in (1.17,1.61):
            beam(24,(x-.08*side,y,h),(x-.08*side,y+1.94,h),.087,n=7)
        u=(i%2)*.79
        strap(19,(x,y,.81+u),(x,y+1.94,1.66-u),.078,.146)
        if i%2==0:beam(3,(x+side*.51,y,-.36),(x,y+1.94,-2.59),.151,n=7)
    for i in range(41):
        y=R(-78,-30);x=side*R(21.6,34);h=R(2.87,6.7)
        crag(x,y,-4,R(4,8),R(4,9),h,i,pick((11,41,42)))
        if i%4==0:brush(x,y,h*.71-4.23,R(4,7),i%3==0)
    for y in (-68,-39.4):
        x=side*20.6
        for k in range(-7,8):
            a=abs(k/7)**3
            box(25,x,y+k*.45,-2.71,2.68-1.3*a,.49,.54+.57*a)
            for s in (-1,1):
                box(19,x+s*(1.22-.63*a),y+k*.45,-2.52,.096,.45,.82+.61*a)
        beam(19,(x-.8,y+1,-2.32),(x+.8,y+1,-1.49),.107)
        for f in (-1,1):
            beam(22,(15.72*side,y+f*2,1.43),(x,y+f*2.87,-1.59),.026,n=4)
box(0,0,-80,-6,48,12,6.6)
for sign in (-1,1):
    watch(12*sign,-80,.6,7.6)
    palisade(sign*7,-85,.59,8)
    for j in (-1,0,1):
        mantlet(sign*(11+j*1.46),-75.51)
save('Qinglan','01 青岚渡 · 铁箍木梁桥')

def cornerWall(x,y,w,d,h):
    slant(0,x,y,.23,w,d,h-.23,.32)
    box(40,x,y,h-.06,w-.48,d-.41,.14)
def revet(x,y,z,n,s):
    # Shoring boards pinned into the packed-earth face after a local collapse.
    for j in range(n):
        block(pick((3,19,9)),x,y-.016*j,z+.191*j,2.65-R(0,.28),.128,.18,0,.048*s)
    for sign in (-1,1):
        a=x+.85*sign
        strap(38,(a,y-.26,z-.31),(a+.11*s,y-.14,z+.191*n+.17),.17,.15)
        for h in (z,z+n*.191-.357):beam(15,(a,y-.24,h),(a,y-.38,h),.044,n=6)
def passage(x,w,h,front,back,s=1):
    # Rows of load-bearing uprights, threshold sockets, crossbeams and lintels.
    for y in (front,(front+back)*.5,back):
        for a in (-1,1):
            u=x+a*(w*.5-.076)
            r=.285*s
            box(3,u,y,.61,2*r,2*r,h-.61)
            for off in (.6,1.19,h-.63):
                box(15,u,y,off,2.13*r,2.14*r,s*.171)
            box(33,u,y,.6,2.38*r,2.32*r,.51*s,.89)
            for j in (0,1):
                box(19,u-a*(.17+j*.28)*s,y,h-.47*s+j*.26*s,1.03*s,.76*s,.28*s)
            strap(24,(u,y,h-1.38*s),(u-1.16*a*s,y,h-.044),.33*s,.287*s)
        box(24,x,y,h-.057,w+s*1.13,.69*s,.52*s)
        box(19,x,y,h+.43*s,w+s*1.43,.75*s,.26*s)
    for j in range(10):box(26,x,front+(back-front)*j/9,h+.21*s,w,(back-front)*.11,.32*s)
def broken_crest(x,y,z,side,damaged=False):
    h=R(.34,.68) if damaged else R(1.03,1.19)
    box(0,x,y,z,1.14,.77,h,.948)
    if not damaged:
        box(7,x,y,z+h-.08,1.19,.8,.103)
    else:
        for i in range(4):
            drum(40,x+R(-.42,.42),y+R(-.25,.25),z+h-.069,.36,.31,R(.1,.41),.62,6,i)
# 2. The bridge lands on a packed-earth approach above the water. The two
# smaller sally ports and six guard racks match the original combat anchors.
hills(-9)
track(-31,11.5,33.97)
box(0,0,-9.75,-7,33.91,42.5,5.51)
for a in [-1,1]:
    for j in range(6):
        stakes(16.086*a,-29.8+6.7*j,pick((3,4)))
        scatter(15.89*a,-28.01+6.7*j,.39,2.01,.95,15)
    for i in range(47):
        x=a*R(16.82,34);y=R(-29.6,12)
        r=R(2.9,6.8)
        h=max(.66,R(1.1,5.23)+(abs(x)-20)*.49)
        crag(x,y,-4.13,min(r,(abs(x)-15.99)*.82),r*.9,h,i,pick((11,41,42)))
        if i%4==0 and abs(x)>19:brush(x,y,h*.71-4.24,R(4,7),i%3==0)
    for y in (-25,-8,4):
        x=a*R(23,29)
        cornerWall(x,y,7,6,4)
        watch(x,y,4,7.9)
# Threshold, sockets and hard, worn stones. A blind tunnel never replaces either opening.
for j in range(7):
    y=11.5+(j+.5)*7.5/7
    x=-29
    while x<28.999:
        nx=min(29,x+R(1.11,2.21))
        if nx>28.42:nx=29
        box(18,(x+nx)*.5,y,.535,nx-x-.017,7.5/7-.018,.065)
        x=nx
box(41,0,15.25,-3,58,7.5,3.528)
for a in (-1,1):
    for x,w in ((6.82,4.64),(21.16,16.6)):
        cornerWall(a*x,15.9,w,5.92,7.43)
        courses(a*x,12.999,.57,w,4,.7)
        courses(a*x,18.57,.57,w,2,.53)
        scatter(a*x,12.34,w*.436,.37,1.15,27)
        if w>10:
            revet(a*(x+.79),12.94,1.81,10,a)
            revet(a*(x-5.17),13.06,3.11,8,-a)
    for j in range(14):
        x=5.11+1.76*j
        if x>6 and x<16:continue
        broken_crest(a*x,13.73,7.46,a,j in (8,12))
    slant(0,a*11,15.95,3.94,5.96,2.88,3.49,.11)
    passage(a*11,3.85,4.34,12.81,18.31,.65)
    watch(19.5*a,16,7.58,9.15)
    # Splintered beams and chipped masonry in the lee of the wall.
    for xx,sh in ((5.8,.3),(8.54,-.25),(13.9,-.31),(15.2,.16)):
        for j in range(6):
            block(pick((3,19,38,24,25)),a*(xx+R(-.39,.49)),R(11.36,12),.69+j*.043,R(.6,1.37),.157,.114,R(-1,1),R(-.22,.33))
        scatter(a*xx,11.51,.52,.44,1.81,24)
        for k in range(9):
            fieldstone(a*(xx+R(-.51,.47)),R(11.47,11.91),.59,R(.15,.48),R(.11,.36),R(.12,.28))
    for j in range(11):
        x=(6.38+j*1.073)*a
        box(3,x,14.28,7.09,.29,3.62,.48)
        beam(3,(x,13.4,6.12),(x,12.57,7.49),.134,n=8)
        box(15,x,12.52,7.18,.251,.16,.26)
    for k in range(12):
        box(19 if k%4==2 else 3,11.82*a,12.78+k*.27,7.53,11.34,.256,.261)
    for x in [8.98,12.1,15.22]:
        for y in [13.13,15.33]:
            box(3,x*a,y,7.75,.236,.242,.913)
            box(15,x*a,y,8.53,.269,.268,.126)
        for j in range(3):
            drum(33,x*a+.18*(j%2),15.62+.32*(j//2),7.78,.53,.47,.44,.62,8)
    for k in range(3):
        x=(7.42+k*3.12)*a
        beam(3,(x-1.24,12.64,7.99),(x+1.24,12.64,7.99),.114,n=10)
        for offset in [-.39,.39]:
            xx=x+offset
            beam(19,(xx,12.22,8.01),(xx,13.67,8.26),.09,n=8)
            beam(15,(xx,12.34,8.03),(xx,12.56,8.07),.099,n=8)
            for z in [7.85,8.03]:box(15,xx,12.62,z,.21,.11,.066)
    for y in [15.32,15.93,16.43]:beam(3,(a*6.61,y,7.99),(a*9.08,y,7.99),.22,n=12)
    for x in (6.1,7.55,14.32,15.75):mantlet(a*x,11.96)
    # A ladder behind the wall but well to the side of the portal.
    for t in (-1,1):beam(19,(a*15+.36*t,18.88,.53),(a*15+.36*t,18.63,8.12),.062,n=7)
    for j in range(20):box(19,a*15,18.94-.011*j,.86+.352*j,.88,.12,.094)
    for y in (13,14.65,16.38,18.04):
        box(24,a*4.72,y,.598,.42,.46,5.95)
passage(0,9.77,6.53,11.78,18.45,1.27)
box(0,0,15.1,6.789,12,6.35,1.1)
for z in (6.56,7.61):box(3,0,11.76,z,12.91,.82,.32)
watch(0,15.08,7.916,16.7,True)
# Straps and timber backing at the two exposed front lintel bearings.
for a in (-1,1):
    for zz,w in ((6.543,1.64),(6.98,1.9),(7.61,2.21)):
        xx=a*4.87
        box(15,xx,11.304,zz,w,.086,.165)
        for k in (-1,0,1):beam(5,(xx+k*w*.35,11.371,zz+.082),(xx+k*w*.35,11.225,zz+.082),.041,n=7)
    for u in (6.26,7.28,8.23):
        for j in range(4):
            fieldstone(a*(u+R(-.31,.29)),R(11.18,11.67),.596,.52,.49,R(.13,.29))
    for x in (4.91,5.04):
        box(15,a*x,11.38,1.02,.076,.108,2.63)
    box(19,a*4.82,11.39,.63,.65,.14,5.77)
    for k in (.78,1.34,4.23,5.72):
        box(15,a*4.82,11.307,k,.77,.112,.165)
        for s in (-1,1):beam(5,(a*4.82+s*.25,11.36,k+.082),(a*4.82+s*.25,11.198,k+.082),.05,n=7)
# Suspended wooden tablet flush with the lintel and exactly behind the dynamic inscription.
box(27,0,11.223,6.52,4.59,.373,1.16)
for s in (-1,1):
    box(19,0,11.049,7.1+s*.545,4.72,.14,.086)
    box(19,2.273*s,11.049,6.532,.084,.14,1.15)
    for z in (6.66,7.53):
        beam(5,(s*2.137,11.094,z),(s*2.137,10.97,z),.055,n=8)
save('YunjinPass','02 云津关 · 夯土关城')


# 3. The yard reads as a garrison, not a reception court. The objective stones
# keep their exact centres, are flush with the road and have three distinct marks.
def sidewall(a,start,end):
    box(0,a*28.03,(start+end)/2,-1.1,2.45,end-start,5.64)
    box(7,a*28.03,(start+end)/2,4.43,2.61,end-start,.21)
    for i in range(int((end-start)/1.84)):
        y=start+.82+i*1.84
        box(40,a*27.67,y,4.58,1.32,1.08,R(.69,1.13),.945)
        if i%3==1:
            box(3,a*26.724,y,.6,.33,.34,4.29)
            box(33,a*26.723,y,.6,.53,.54,.48,.87)
            scatter(a*26.80,y,.16,1.45,1,12)
        if i%5==2:
            # Buttressed repair over a collapsed section of facing. Entirely outside the playable bounds.
            for k in range(8):
                block(pick((24,25,19,38)),a*26.715,y,1.73+.16*k,2.24+R(-.35,.51),.12,.155,pi*.5,R(-.039,.036))
            for d in (-1,1):
                strap(27,(a*26.454,y+d*.96,.61),(a*26.716,y+d*.81,3.38),.157,.17)
            scatter(a*26.807,y,.20,1.54,1.45,25)
        if i%7==2:
            brush(30.06*a,y,3.3,R(4.9,8.7),i%2==1)
    for j in range(4):
        y=start+4.54+9.5*j
        box(0,a*34.17,y,-1,10,7.6,2.96)
        hall(a*34.17,y,1.94,11.2,8.5,4.21,5,False,j%2==0)
def seal(x,y):
    # A chipped stone band, dovetails and weathered cast bronze.
    for j in range(6):
        for k in range(6):
            if 0<j<5 and 0<k<5:continue
            fieldstone(x+j-2.5,y+k-2.5,.54,.988,.989,R(.066,.076),pick((31,33,41,32)))
    box(36,x,y,.591,4.128,4.128,.021)
    for s in (-1,1):
        for a in (0,pi/2):
            def pin(d,v,w,h,z=.617,c=34):
                block(c,x+s*d*cos(a)-v*sin(a),y+s*d*sin(a)+v*cos(a),z,w,h,.008,a)
            pin(1.924,0,.092,3.94)
            pin(1.712,0,.067,3.41,.616,30)
            for j in (-1,1):
                pin(1.42,j*1.583,.396,.072)
                pin(1.222,j*1.37,.076,.49)
                pin(1.35,j*1.171,.216,.082)
                for v in (.38,1.03,1.8):
                    drum(5,x+s*1.834*cos(a)-j*v*sin(a),y+s*1.834*sin(a)+j*v*cos(a),.62,.079,.079,.018,.58,7)
    # Flush campaign tablet, cut corners with a raised gilt rim around a
    # dark timber inset. BattlefieldScenes adds the Chinese inscription at
    # runtime from the same camp names that appear on the command strip.
    def tablet(a,b,cut,z):
        return [(x+u,y+v,z) for u,v in (
            (-a+cut,-b),(a-cut,-b),(a,-b+cut),(a,b-cut),
            (a-cut,b),(-a+cut,b),(-a,b-cut),(-a,-b+cut))]
    last=tablet(1.641,.78,.119,.609)
    for c,a,b,corner,z in ((15,1.612,.752,.111,.636),
                           (34,1.584,.724,.102,.652),
                           (5,1.497,.637,.084,.652),
                           (34,1.473,.613,.078,.638)):
        current=tablet(a,b,corner,z)
        for j in range(8):
            face(c,last[j-1],last[j],current[j],current[j-1])
        last=current
    face(27,*last)
    for u in (-1,1):
        for v in (-1,1):
            drum(5,x+u*1.414,y+v*.678,.652,.069,.069,.012,.62,8)
track(19,57.86,57.93)
for x in (0,-15,15):seal(x,34)
for a in (-1,1):
    sidewall(a,19,57.86)
    for j,y in enumerate((27,46)):wreck(a*22,y,(a==1)^j)
    # Two outworks flank the march line; no support in the 32m clear zone.
    x=a*21.55
    slant(0,x,56.84,.6,8.6,4.65,4.13,.27)
    courses(x,54.57,.59,8.49,3,.427)
    watch(x,56.84,4.7,10.09)
    for u in (-1,1):
        scatter(x+u*2.54,54.16,.71,.59,1.21,14)
        mantlet(x+u*2.97,54.14)
    revet(x,54.564,1.62,9,a)
    for y in (23.71,37.85,51.07):palisade(a*26.72,y,.6,2.94)
save('Sanyin','03 三印台 · 戍营校场')
# Tripo command pavilions are placed by the Unity importer with their own
# PBR maps. Only the existing earth and fortifications belong to this mesh.

# 4. The last stand on an older, deeply worn parade ground below a fortified hall.
hills(91)
cliffline(137)
track(57.86,95.8,57.93)
box(0,0,106,-3,80,20.42,3.6)
for a in (-1,1):
    sidewall(a,57.86,100.05)
    for j,y in enumerate((67,86)):wreck(a*22,y,(a==-1)^j)
    for x in (13.5,21.25):
        for j in range(5):
            xx=(x+R(-1.03,1.03))*a
            block(pick((24,19,27)),xx,96.78,.76,2.02,.197,.27,R(-1.2,1.2),.11)
    for x in (10,18,25):
        mantlet(a*x,96.86)
        scatter(a*x,96.59,1.28,.67,1.12,15)
    watch(25.1*a,106,.6,10.5)
    brush(a*25,99,.63,8.21,True)
for i in range(9):
    y=97.53+i*.529
    box(41,0,y,.6,39-i*.39,.57,.23*(i+1))
    for j in range(22):
        dx=(39-i*.39)/22
        box(pick((31,33,33,41)),(j-10.5)*dx,y,.76+i*.23,dx-.028,.596,.093)
box(0,0,108.54,-.61,45,13.83,3.28)
hall(0,108.4,2.67,44.85,14,7.9,11,True,True)
hall(0,108.4,12.16,32.45,10.32,4.38,9,True)
for a in (-1,1):
    for j in range(4):
        x=a*(5.01+j*4.13)
        post(x,102.09,2.65,6.78,.37,True)
        bracket(x,102.09,9.39,1.27)
        balustrade(x,102,2.68,3.98)
    # Blackened timber ramp and its side ties.
    for x in (4.4,13.68):
        strap(3,(a*x,97.33,.78),(a*x,101.85,2.88),.252,.215)
        strap(19,(a*x,97.33,1.71),(a*x,101.85,3.81),.137,.164)
        for i in range(5):post(a*x,97.55+i*1.063,.78+i*.478,1.076,.142)
for k in range(3):box(15 if k==1 else 33,0,95.56,.60+k*.184,1.69-.4*k,1.42-.32*k,.188)
save('Wangqi','04 王旗台 · 点将台')

# Loose props for the city wall. Origins are at the centres of mass. The
# separate submeshes allow stone, bark and iron to share existing PBR materials.
random.seed(84361)
import bmesh
rock=bmesh.new()
bmesh.ops.create_icosphere(rock,subdivisions=3,radius=.49)
for v in rock.verts:
    v.co*=R(.94,1.06)
    v.co.x*=1.13
    v.co.z*=.89
for f in rock.faces:
    c=f.calc_center_median()
    seam=sin(18*(c.z-.43*c.x+.19*c.y))
    face(32 if seam>.74 else 33,*(tuple(v.co) for v in f.verts))
rock.free()
beam(3,(-1.48,0,0),(1.48,0,0),.321,n=18)
for i in range(18):
    a=i*pi/9
    y,z=.318*cos(a),.318*sin(a)
    beam(20 if i%3 else 19,(-1.49,y,z),(1.49,y,z),.024,n=5)
for side in (-1,1):
    beam(20,(side*1.48,0,0),(side*1.52,0,0),.314,n=18)
    for x in [1.21,.98]:
        beam(15,(side*(x-.045),0,0),(side*(x+.045),0,0),.348,n=18)
    for radius in [.12,.205,.257]:
        ring=[(side*1.528,radius*cos(i*pi/10),radius*sin(i*pi/10)) for i in range(21)]
        line(3,ring,.009,4)
save('FortGear','道具 · 礌石与守城滚木')
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(out/'FourBattlefields.blend'),compress=True)
