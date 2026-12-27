"""Remove anatomically impossible finger and arm influences from leg cloth.

This code runs on an immutable copy of the LAST stage3 output, never on a Studio
source. Exact byte comparisons outside the joint and weight arrays are mandatory.
A connected panel needs both dominant lower-body weights and clearance from all hands.
Ambiguous sleeves are left unchanged and flagged for review.
"""
import collections, hashlib, math, struct

def smooth(x):
    t=min(1.,max(0.,x))
    return t*t*(3.-2.*t)

def patch(blob, gl, geo):
    def check(ok,reason):
        if not ok:raise ValueError(reason)
    doc=gl.doc
    check(len(doc['buffers'])==1 and not doc.get('animations'),'Expected a self-contained refined skin')
    layer=gl.primitive['attributes']
    check(not ('JOINTS_1' in layer or 'WEIGHTS_1' in layer),'Extra skinning layer')
    names=[doc['nodes'][i]['name'].split(':')[-1] for i in doc['skins'][0]['joints']]
    body={k.split(':')[-1]:v for k,v in geo['joints'].items()}
    own={k:i for i,k in enumerate(names)}
    armJoints={idx for idx,name in enumerate(names) if 'Hand' in name or 'Arm' in name or 'Shoulder' in name}
    j=gl.values(layer['JOINTS_0'],'VEC4');w=gl.values(layer['WEIGHTS_0'],'VEC4')
    base=28+struct.unpack_from('<I',blob,12)[0]
    def region(k,typ):
        acc=doc['accessors'][layer[k]]
        view=doc['bufferViews'][acc['bufferView']]
        size=4*struct.calcsize('<'+typ)
        check(acc['type']=='VEC4' and acc['count']==gl.count and view.get('byteStride',size)==size and view['buffer']==0,'Unexpected weight array layout')
        offset=base+view.get('byteOffset',0)+acc.get('byteOffset',0)
        return (offset,offset+size*gl.count)
    check(j.typecode in ('B','H') and w.typecode=='f','Expected raw floats and byte/short bone indices')
    jr,wr=region('JOINTS_0',j.typecode),region('WEIGHTS_0','f')
    reserved=sorted((jr,wr))
    check(base<=reserved[0][0]<reserved[0][1]<=reserved[1][0]<reserved[1][1]<=len(blob),'Overlapping skin arrays')
    # Same vertex position across a UV cut belongs to the same island.
    pos=[(gl.positions[i],-gl.positions[i+2],gl.positions[i+1]) for i in range(0,len(gl.positions),3)]
    parent=list(range(len(pos)))
    def find(i):
        while parent[i]!=i:
            parent[i]=parent[parent[i]]
            i=parent[i]
        return i
    def union(a,b):
        a,b=find(a),find(b)
        if a!=b:parent[max(a,b)]=min(a,b)
    seam={}
    for i,p in enumerate(pos):union(i,seam.setdefault(p,i))
    for i in range(0,len(gl.indices),3):
        a,b,c=gl.indices[i:i+3];union(a,b);union(a,c)
    islands=collections.defaultdict(list)
    for i in range(len(pos)):islands[find(i)].append(i)
    waist=body['Hips']
    legRise=waist[2]-.5*(body['LeftLeg'][2]+body['RightLeg'][2])
    check(legRise>.05 and body['LeftUpLeg'][0]>body['RightUpLeg'][0],'Unsupported leg geometry')
    legGap=body['LeftUpLeg'][0]-body['RightUpLeg'][0]
    palms=[body[s+'Hand'] for s in ('Left','Right')]
    fingerChain=[x for k,x in body.items() if 'Hand' in k and not k.startswith('socket_')]
    lowerJoints={own[t] for t in ('Hips','LeftUpLeg','RightUpLeg')}
    def panel(i):
        x,_,z=pos[i]
        lower=sum(w[k] for k in range(4*i,4*i+4) if j[k] in lowerJoints)
        # The approved Bow waist accessories include two short separate loops and
        # the connected lower scale plates. Bilateral forearm leak is below 7%.
        # Only remove forearm influence on already thigh-weighted points, never the sleeve.
        if (geo['mesh']=='tripo_node_01a2b8d6-c6de-78aa-962b-6ee0ff0840d9' and lower >= .58 and abs(x-waist[0]) < .78*handWidth
            and -.35*legRise <= waist[2]-z <= 1.18*legRise
            and arm_weight(i)<.08 and min(math.dist(b,pos[i]) for b in fingerChain)>.88*legGap
            and all(j[k] not in armJoints or names[j[k]] in ('RightForeArm','LeftForeArm') for k in range(4*i,4*i+4) if w[k]>1e-6)):
            return True
        # Inspect connected outer hems beyond the centre stripe. Do not
        # relabel a cuff: require residual lower-body support, a detached
        # anatomical position and NO actual elbow or upper-arm influence.
        if (lower >= .38 and abs(x-waist[0]) < .82 * handWidth
            and -.18*legRise <= waist[2]-z <= 1.31*legRise
            and min(math.dist(b,pos[i]) for b in fingerChain) > .60*legGap
            and all(j[k] not in armJoints or 'Hand' in names[j[k]] for k in range(4*i,4*i+4) if w[k]>1e-6)):
            return True
        return (lower>=.65 and abs(x-waist[0])<.66*handWidth and
                -.05*legRise<=waist[2]-z<=1.12*legRise and
                min(math.dist(b,pos[i]) for b in fingerChain)>.9*legGap and
                all(j[k] not in armJoints or 'Hand' in names[j[k]] for k in range(4*i,4*i+4) if w[k]>1e-6))
    handWidth=min(abs(h[0]-waist[0]) for h in palms)
    def arm_weight(i):
        return sum(w[k] for k in range(i*4,i*4+4) if j[k] in armJoints)
    affected=[];keep=[];out=bytearray(blob)
    for island,ids in islands.items():
        leaks=[i for i in ids if arm_weight(i)>1e-6]
        if not leaks:continue
        x=[pos[i][0]-waist[0] for i in ids];z=[(pos[i][2]-waist[2])/legRise for i in ids]
        guarded= len(ids)>32 and min(x)<-legGap*.24 and max(x)>legGap*.24 and \
            max(abs(min(x)),abs(max(x))) < handWidth*.82 and -1.27<min(z)<-.25 and -.20<max(z)<.34
        if not guarded:
            candidates=[i for i in leaks if panel(i)]
            safeSet=set(candidates)
            suspect=[i for i in leaks if i not in safeSet and -1.24<(pos[i][2]-waist[2])/legRise<.25 and
                    abs(pos[i][0]-waist[0])<.64*handWidth and arm_weight(i)>.05]
            if suspect: keep.append({'component':island,'vertices':len(suspect),'peak':max(map(arm_weight,suspect))})
            if not candidates:continue
            leaks=candidates
        # A separated skirt cannot share a wrist. Leave confidently labelled lower-body
        # weights intact and redistribute only the impossible arm/hand mass. The upper
        # belt follows the pelvis; the two tabards below follow their respective thighs.
        before_nonzero=0
        for i in leaks:
            p=pos[i];u=arm_weight(i)
            before_nonzero+=int(u>.05)
            bucket=collections.defaultdict(float)
            for k in range(i*4,i*4+4):
                if j[k] not in armJoints and w[k]>0:bucket[j[k]]+=float(w[k])
            # For a high-confidence central panel preserve the relative weights
            # already on the lower body. No inferred leg blend for connected parts.
            down=smooth(((waist[2]-p[2])/legRise+.03)/.88)
            left=smooth(.5+(p[0]-waist[0])/(legGap*.85))
            if guarded:
                bucket[own['Hips']]+=u*(1-down)
                bucket[own['LeftUpLeg']]+=u*down*left
                bucket[own['RightUpLeg']]+=u*down*(1-left)
            choices=sorted(((v,k) for k,v in bucket.items() if v>1e-8),reverse=True)[:4]
            total=sum(v for v,k in choices)
            check(total>0,'Unweighted skirt vertex')
            vv=[v/total for v,k in choices];jj=[k for v,k in choices]
            struct.pack_into('<4'+j.typecode,out,jr[0]+i*4*j.itemsize,*(jj+[0]*(4-len(jj))))
            struct.pack_into('<4f',out,wr[0]+i*16,*(vv+[0.]*(4-len(vv))))
        affected.append(dict(component=island,rule='separate_skirt' if guarded else 'lower_body_panel',size=len(ids),changed=len(leaks),overFivePercent=before_nonzero,
              peak=max(map(arm_weight,leaks)),rangeX=[min(x),max(x)],ratioBelowHips=[min(z),max(z)]))
    safe=out[:reserved[0][0]]==blob[:reserved[0][0]] and out[reserved[0][1]:reserved[1][0]]==blob[reserved[0][1]:reserved[1][0]] and out[reserved[1][1]:]==blob[reserved[1][1]:]
    check(safe,'Unexpected write outside skin arrays')
    return bytes(out), dict(version=2,components=len(islands),armLeakRepaired=affected,unresolved=keep,onlyWeightsAndJoints=safe,
             input_sha256=hashlib.sha256(blob).hexdigest(),output_sha256=hashlib.sha256(out).hexdigest())
