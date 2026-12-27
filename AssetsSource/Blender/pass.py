import bpy, math, random, os, struct
from math import sin,cos,pi
from pathlib import Path
base=Path(__file__).resolve().parent
random.seed(42)
R=random.uniform
bpy.ops.wm.read_factory_settings(use_empty=True)
palette='71645b 9a897b ab9984 452926 892417 e2a450 243d41 345557 206175 81cadd ffbd56 434652 535b39 254537 af2217 212b38'.split()
groups={}
def face(c,*points):
 v,f=groups.setdefault(c,([],[]))
 f.append(tuple(range(len(v),len(v)+len(points))))
 v.extend(points)
def drum(c,x,y,z,w,d,h,t=1,n=4,twist=0):
 def ring(a,b):
  return [(x+w*a*cos(i*2*pi/n+twist)/2,y+d*a*sin(i*2*pi/n+twist)/2,z+b) for i in range(n)]
 l,u=ring(1,0),ring(t,h)
 face(c,*l[::-1]);face(c,*u)
 for i in range(n):face(c,l[i-1],l[i],u[i],u[i-1])
def box(c,x,y,z,w,d,h,t=1):drum(c,x,y,z,w*2**.5,d*2**.5,h,t,4,pi/4)
def beam(c,a,b,r,end=None,n=6):
 from mathutils import Vector
 a,b=Vector(a),Vector(b)
 q=(b-a).to_track_quat('Z','Y')
 def ring(o,R): return [tuple(o+q@Vector((R*cos(2*pi*i/n),R*sin(2*pi*i/n),0))) for i in range(n)]
 l,u=ring(a,r),ring(b,end if end is not None else r)
 face(c,*l[::-1]);face(c,*u)
 for i in range(n):face(c,l[i-1],l[i],u[i],u[i-1])
def roof(x,y,z,w,d,g=6):
 for i in range(24):
  def p(j,k,s):
   a=j/12-1
   return (x+a*w*(.5-.18*k),y+s*d*.5*(1-k),z+w*(.13*k*k+.065*a**6*(1-k)))
  for s in (-1,1):
   for k in range(5):
    q=[p(i,k/5,s),p(i,(k+1)/5,s),p(i+1,(k+1)/5,s),p(i+1,k/5,s)]
    face(g if i%3 else (7 if g==6 else 2),*(q if s==1 else q[::-1]))
   if w>=8 and s==-1:
    for j in range(2):
     for k in range(5):
      beam(5 if i in [0,23] else g,p(i+j*.5,k/5,s),p(i+j*.5,(k+1)/5,s),w*.0045,n=5)
    beam(5,p(i,0,s),p(i+1,0,s),.08)
    if i in [0,23]:
     a,b,c=p(i if i==0 else 24,0,s)
     beam(5,(a,b,c),(a+(-1 if i==0 else 1)*w*.056,b,c+w*.06),.17,.025)
   a,b=p(i,0,s),p(i+1,0,s)
   face(5,a,b,(*b[:2],b[2]-.19),(*a[:2],a[2]-.19))
 box(5,x,y,z+.13*w,w*.75,.24,.26)
def tower(x,y,z,w):
 for j in range(2):
  box(4,x,y,z,w*.73,w*.39,w*.17)
  for i in range(-3,4):
   a=x+i*w*.1
   box(10,a,y-w*.2,z+w*.05,w*.061,.1,w*.07)
   box(3,a,y-w*.21,z+w*.08,w*.01,.13,w*.09)
   box(5,a,y-w*.21,z,w*.08,.22,.12)
  for k in range(-4,5):
   ax=x+w*k*.087
   box(4,ax,y-w*.207,z,w*.016,w*.039,w*.16)
   box(5,ax,y-w*.21,z+w*.121,w*.022,w*.041,w*.012)
   box(3,ax,y-w*.223,z+w*.143,w*.053,w*.075,w*.018)
   box(5,ax,y-w*.25,z+w*.153,w*.078,w*.075,w*.008)
   if k in (-4,4):
    drum(14,ax,y-w*.258,z+w*.031,w*.044,w*.044,w*.069,1,10)
    for f in [.021,.098]:drum(5,ax,y-w*.258,z+w*f,w*.039,w*.039,w*.011,1,10)
  roof(x,y,z+w*.16,w,w*.58,5 if y>40 else 6)
  z+=w*.235;w*=.75
box(8,0,0,-8,220,190,1)
for s in (-1,1):
 for i in range(145):
  x,y=s*R(24,68),R(-32,82)
  if y>9:x=s*max(38,abs(x))
  h=R(2,14)+max(0,abs(x)-30)*.59
  drum(random.choice([0,11,11,12]),x,y,-9,R(6,14),R(7,16),h,R(.32,.88),7)
  for j in range(3):
   a,b=x+R(-2,2),y+R(-2,2)
   box(3,a,b,h-9,.26,.26,2)
   for k in range(4):
    dx,dz=sin(2.4*k+j),cos(2.4*k+j)
    beam(3,(a,b,h-8),(a+dx,b+dz,h-7.6+k*.44),.10,.04,4)
    drum(13 if k<2 else 12,a+dx,b+dz,h-7.6+k*.44,3.65-k*.41,3-k*.35,.66,.43,7)
 for i in range(10):
  box(9 if i%3 else 8,s*(18+i*.37),8,R(-7,-6),.39,R(.6,1.6),9)
  drum(9,s*(18+i*.37),7,-7,2,3,R(.4,1.7),.45,7)
 for y in [-15,3,27,51]:
  sx=s*(26 if y<10 else 32)
  box(0,sx,y,-8,8,8,14,.8);tower(sx,y,6,8)
for i in range(75):drum(11,R(-80,80),R(82,117),-8,30,30,R(13,33),.12,7)
def stone_bridge(x,w):
 box(0,x,-9,-1,w,44,1.55)
 for i in range(44):
  for j in range(w//2):box(random.choice([1,1,1,2]),x-w/2+1+2*j,i-30.5,.55,1.978,.976,.05)
 for s in (-1,1):
  a=x+s*(w/2-.15)
  box(0,a,-9,.6,.33,44,.46)
  for i in range(-30,14,2):
   box(1,a,i,.6,.54,.54,.87);box(2,a,i,1.47,.61,.61,.18)
   if i%6==0:
    box(3,a,i,1.65,.42,.42,.35);box(10,a,i,2,.42,.42,.55);box(5,a,i,2.55,.7,.7,.35,.15)
  for i in range(-29,14,6):box(0,a-s,i,-8,2,2,7.5)
 for i in range(-29,14,6):
  box(0,x,i,-1.5,w-.8,2.1,.51)
  for k in (-6,6):box(0,x+k,i,-8,2.4,2.4,6.5)
stone_bridge(0,32)
# A level parade ground. Raised curbs, buttresses and towers stay outside it.
box(1,0,40,-2,58,56,2.54)
for row in range(34):
 for col in range(24):
  x=(col-11.5)*2.4
  y=17.75+row*1.5
  box(2 if (col in [0,23] or row in [1,27]) else 1,x,y,.54,2.38,1.48,.06)
for s in (-1,1):
 box(0,28.5*s,41,0,1,49,4.1)
 box(6,28.5*s,41,4.1,1.7,49,.31)
 for y in range(19,66,3):
  box(4,27.93*s,y,.6,.33,.4,3.64)
  box(2,27.93*s,y,.6,.52,.63,.55)
for s in (-1,1):
 box(0,s*16.5,16,-7,24,5,14)
 for i in range(5,29):
  box(1,s*i,13.5,6.7,.72,.7,1.2)
 tower(18*s,16,7,9)
 box(4,5*s,14,0,1,5,8)
 for z in [1,6.7]:box(5,5*s,14,z,1.3,5.2,.42)
box(4,0,14,6.4,12,5,1.5);tower(0,14,7.9,17)
box(3,0,11.4,6.6,4,.25,1)
for i in [-1,1]:
 box(5,0,11.24,7.1+i*.46,4,.09,.075)
 box(5,1.95*i,11.24,6.65,.075,.09,.96)
 for k in range(4):
  box(3,i*(4.45-k*.34),12.12,5.29+k*.30,1,.55,1.1)
  box(5,i*(4.45-k*.34),11.823,5.29+k*.30,1,.05,.09)
 for x in [5.55,8.5]:
  box(4,x*i,13,0,.4,1,6.77)
  for h in [.68,5.77,6.1]:box(5,x*i,12.93,h,.49,1.08,.136)
 for j in range(7):
  x=i*(6.7+j*2.5)
  box(2,x,13.16,5.5,.54,.79,1.11,.83)
  box(0,x,13.4,0,.66,.67,5.53,1.2)

# Preserve the serialized Pass15 slot. RefreshTerrain must also overwrite
# its previous geometry after removing the baked sentries.
groups[15]=([],[])

tower(0,66,.6,32)
# Leave the three seal zones level. Raised fire bowls sit off the main routes.
for x,y in [(-22,27),(22,27),(-22,46),(22,46)]:
 for i in range(3):drum(3 if i==1 else 5,x,y,.6+i*.34,4-i,4-i,.34,1,12)
 drum(5,x,y,1.6,2,2,1,1.55,12)
 for j in range(14):drum(random.choice([10,14,5]),x+R(-1,1),y+R(-.7,.7),2.6,.7,.7,R(.7,2.4),.03,6)
def export(name):
 with open(base/(name+'.bin'),'wb') as out:
  out.write(struct.pack('<i',len(groups)))
  for c,(v,f) in sorted(groups.items()):
   mesh=bpy.data.meshes.new(name+str(c));mesh.from_pydata(v,[],f);mesh.update()
   obj=bpy.data.objects.new(mesh.name,mesh);bpy.context.collection.objects.link(obj)
   col=tuple(bytes.fromhex(palette[c]))
   mat=bpy.data.materials.new(mesh.name);mat.diffuse_color=tuple((a/255)**2.2 for a in col)+(1,);mesh.materials.append(mat)
   mesh.calc_loop_triangles()
   out.write(struct.pack('<3Bii',*col,len(v),len(mesh.loop_triangles)))
   for a,b,h in v:out.write(struct.pack('<fff',a,h,b))
   for tri in mesh.loop_triangles:out.write(struct.pack('<iii',*tri.vertices[::-1]))
 groups.clear()
# Ridge behind the attacking camp, and firs filling the skyline during reverse shots
for j in range(86):
 x=R(-68,68)
 y=R(-73,-36)
 h=R(12,27)
 drum(11,x,y,-9,R(9,20),R(9,22),h,.23,8)
 for i in range(3):drum(13,x,y,h-9+i*.84,5-i,5-i,1.7,.25,8)
export('Pass')
for s in (-1,1):
 box(3,s*2.23,13,.6,4.42,.5,5.8)
 for i in range(1,8):
  for j in range(1,9):box(5,s*i*.55,12.7,.8+j*.59,.13,.15,.13)
 x=s*1.23
 beam(3,(x,12.66,3.51),(x,12.42,3.51),.81,.74,24)
 for k in range(20):
  a=k*pi/10;b=a+pi/10
  beam(5,(x+.78*cos(a),12.35,3.51+.78*sin(a)),(x+.78*cos(b),12.35,3.51+.78*sin(b)),.053)
  beam(5,(x+.39*cos(a),12.14,2.98+.43*sin(a)),(x+.39*cos(b),12.14,2.98+.43*sin(b)),.067)
  beam(5,(x+.39*cos(a),12.36,3.54+.39*sin(a)),(x+.69*cos(a+.2),12.24,3.54+.69*sin(a+.2)),.164,.037)
 beam(5,(x,12.48,3.55),(x,12.14,3.4),.49,.29,10)
 for k in [-1,1]:
  beam(3,(x+.15*k,12.11,3.5),(x+.32*k,12.16,3.63),.052,.039)
  beam(5,(x+.05*k,12.12,3.6),(x+.36*k,12.18,3.8),.08,.04)
 for h in [.7,5.98]:box(5,s*2.23,12.695,h,4.35,.077,.12)
 box(5,s*.101,12.69,.69,.11,.06,5.41)
export('Doors')
bpy.ops.wm.save_as_mainfile(filepath=str(base/'Yunjin.blend'))
