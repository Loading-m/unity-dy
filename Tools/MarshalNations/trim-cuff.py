"""Audit skirt islands and remove interference only on individually approved parts.

Local post-process of the *derived* stage-3 GLB, immediately before the final
Blender check and FBX export. No vertex, index, UV, normal, map or bone changes.
"""
import hashlib
import json
from pathlib import Path
import struct
import sys
from collections import defaultdict

# Per-source manual review. Bounding boxes are in the stage-3 +Z frame.
# Require both component topology and a matching hip/leg weight signature.
APPROVED = {
    "Marshal_Yan_v01": {
        "sha256":"f1a4bb5a1788738154ede7f6eab12a88fbfed90aaaaae216fee78208438fd8bd",
        "minSupport":.78,
        "islands":[
            ("right hip plate","RightUpLeg",78,(-.1345,.4526,-.0286),(-.0896,.5391,.0032)),
            ("left hip plate","LeftUpLeg",78,(.0896,.4526,-.0286),(.1345,.5391,.0032)),
            ("right lap plate","RightUpLeg",70,(-.0945,.4463,.0808),(-.0515,.5396,.1116)),
            ("left lap plate","LeftUpLeg",70,(.0515,.4463,.0808),(.0945,.5396,.1116)),
            ("right blue hem","RightUpLeg",133,(-.1448,.3208,-.0730),(-.0105,.4858,.1150)),
            ("left blue hem","LeftUpLeg",133,(.0105,.3208,-.0730),(.1448,.4858,.1150)),
            # The outer armour and trousers are connected to larger shells, unlike
            # the six separate trims. Only the four measured patches are eligible.
            ("right lower mail","RightUpLeg",11570,(-.2502,.3716,-.1208),(.2502,.8433,.1208)),
            ("left lower mail","LeftUpLeg",11570,(-.2502,.3716,-.1208),(.2502,.8433,.1208)),
            ("right trouser","RightUpLeg",4298,(-.1458,0,-.0647),(.1458,.4785,.1184)),
            ("left trouser","LeftUpLeg",4298,(-.1458,0,-.0647),(.1458,.4785,.1184)),
        ],
        "lowerTrim":{"right lower mail":297,"left lower mail":245,"right trouser":58,"left trouser":68}
    },
    "Marshal_Chu_v01": {
        "sha256":"c5b485ee31bf24259541d94451a4253eec29f181f633f926992c7ddb8a288254",
        # The two isolated hip flaps still retain at least 24.68% lower-body
        # assignment and over 68% average weight on the correct thigh.
        "minSupport":.24,
        "islands":[
            ("right split crimson skirt","RightUpLeg",644,(-.1414,.3794,-.0627),(-.0198,.5903,.0857)),
            ("left split crimson skirt","LeftUpLeg",644,(.0203,.3794,-.0627),(.1414,.5903,.0857)),
        ]
    },
    "Marshal_Qi_v01": {
        "sha256":"392aacb219c7c0760ec1e5322dbe9ae9f17ac0c39395631000deac6dcd951d0e",
        "islands":[
            ("right split green skirt","RightUpLeg",260,(-.1492,.3696,-.0974),(-.0183,.5684,.0818)),
            ("left split green skirt","LeftUpLeg",260,(.0183,.3696,-.0974),(.1492,.5684,.0818)),
        ]
    }
}
def digest(data):
    return hashlib.sha256(data).hexdigest()

def process(original,derived,target,report,tag):
    if original.resolve()==target.resolve() or derived.resolve()==target.resolve():
        raise ValueError("Preserve inputs")
    source_hash=digest(original.read_bytes())
    rule=APPROVED.get(tag)
    if rule and source_hash!=rule["sha256"]:
        raise ValueError("Different Studio source. Review this outfit again.")
    buf=bytearray(derived.read_bytes())
    before=digest(buf)
    magic,version,total,length,kind=struct.unpack_from("<4sIIII",buf)
    assert magic==b"glTF" and version==2 and kind==0x4e4f534a and total==len(buf)
    doc=json.loads(buf[20:20+length])
    binary=28+length
    geom,=doc["meshes"]
    prim,=geom["primitives"]
    assert prim.get("mode",4)==4
    skin,=doc["skins"]
    names=[doc["nodes"][i]["name"].split(":")[-1] for i in skin["joints"]]
    def read(number):
        a=doc["accessors"][number]
        view=doc["bufferViews"][a["bufferView"]]
        assert "sparse" not in a and not view.get("byteStride") and view["buffer"]==0
        count={"SCALAR":1,"VEC3":3,"VEC4":4}[a["type"]]
        width={5121:"B",5123:"H",5125:"I",5126:"f"}[a["componentType"]]
        fmt=struct.Struct("<"+str(count)+width)
        offset=binary+view.get("byteOffset",0)+a.get("byteOffset",0)
        return [fmt.unpack_from(buf,offset+i*fmt.size) for i in range(a["count"])],fmt,offset
    attr=prim["attributes"]
    points,_,_=read(attr["POSITION"])
    flat,_,_=read(prim["indices"])
    joints,jfmt,jo=read(attr["JOINTS_0"])
    weights,wfmt,wo=read(attr["WEIGHTS_0"])
    assert wfmt.format=="<4f" and len(points)==len(joints)==len(weights) and "WEIGHTS_1" not in attr
    assert not {"max","min"}.intersection(doc["accessors"][attr["WEIGHTS_0"]])
    # Reconnect UV seams for analysis only. The geometry stays byte-for-byte intact.
    canonical={}
    leader=[canonical.setdefault(tuple(round(x,5) for x in p),i) for i,p in enumerate(points)]
    def root(i):
        while leader[i]!=i:
            leader[i]=leader[leader[i]]
            i=leader[i]
        return i
    tri=[(flat[i][0],flat[i+1][0],flat[i+2][0]) for i in range(0,len(flat),3)]
    for x,y,z in tri:
        a,b,c=map(root,(x,y,z))
        leader[b]=a
        leader[c]=a
    components=defaultdict(list)
    for t in tri:components[root(t[0])].append(t)
    isolation={}
    notices=[]
    covered=set()
    for faces in components.values():
        ids=sorted({i for f in faces for i in f})
        lo=tuple(min(points[i][k] for i in ids) for k in range(3))
        hi=tuple(max(points[i][k] for i in ids) for k in range(3))
        arm=lambda name:"Hand" in name or "Arm" in name or "Shoulder" in name
        leg=lambda name:name in ("LeftUpLeg","RightUpLeg","Hips","Spine","Spine1")
        def weight(i,which):
            return sum(w for j,w in zip(joints[i],weights[i]) if which(names[j]))
        bad=[weight(i,arm) for i in ids]
        base=[weight(i,leg) for i in ids]
        mixed=[i for i,a,b in zip(ids,bad,base) if a>.08 and b>.25 and points[i][1]<.64]
        if mixed:
            notices.append(dict(triangles=len(faces),vertices=len(ids),mixed=len(mixed),
                maximum=round(max(weight(i,arm) for i in mixed),5),bounds=[lo,hi]))
        for name,anchor,size,lower,upper in rule["islands"] if rule else []:
            if size!=len(faces) or max(abs(a-b) for a,b in zip(lo+hi,lower+upper))>.00035:continue
            if name in covered:raise ValueError("Ambiguous component: "+name)
            covered.add(name)
            chosen=ids
            trim=rule.get("lowerTrim",{}).get(name)
            if trim:
                side=-1 if anchor=="RightUpLeg" else 1
                chosen=[i for i in ids if points[i][0]*side>0 and points[i][1]<.46
                        and weight(i,lambda b:"Hand" in b)>0]
                if len(chosen)!=trim or any(weight(i,arm)>.08 or weight(i,lambda b:b.endswith("UpLeg"))<.53 for i in chosen):
                    raise ValueError("Unexpected lower clothing patch: "+name)
            if sum(weight(i,lambda b:b==anchor) for i in chosen)/len(chosen)<.65:
                raise ValueError("Unexpected attachment on "+name)
            fixed=0
            prior=[weight(i,arm) for i in chosen]
            for i,w in zip(chosen,prior):
                if w<=0:continue
                keep=[(j,u) for j,u in zip(joints[i],weights[i]) if u>0 and not arm(names[j])]
                remaining=sum(u for j,u in keep)
                if remaining<rule.get("minSupport",.35):raise ValueError("Reject automatic correction, inspect "+name)
                weights[i]=tuple([u/remaining for j,u in keep]+[0.]*(4-len(keep)))
                joints[i]=tuple([j for j,u in keep]+[0]*(4-len(keep)))
                wfmt.pack_into(buf,wo+i*wfmt.size,*weights[i])
                jfmt.pack_into(buf,jo+i*jfmt.size,*joints[i])
                fixed+=1
            assert max(weight(i,arm) for i in chosen)==0
            isolation[name]=dict(triangles=len(faces),vertices=len(chosen),corrected=fixed,
                                  beforeMax=round(max(prior),6),afterMax=0)
    if rule and covered!={q[0] for q in rule["islands"]}:raise ValueError("Expected panel not found")
    assert len(buf)==total and all(abs(sum(row)-1)<.001 for row in weights)
    assert all(0<=w<=1.000001 for row in weights for w in row)
    target.write_bytes(buf)
    payload=dict(tag=tag,source=source_hash,stage3=before,after=digest(buf),reviewedPanels=isolation,
        beforeReview=notices)
    report.write_text(json.dumps(payload,ensure_ascii=False,indent=2)+"\n")
    print("Cuff isolation",tag,len(notices),"review items",isolation)

if __name__=="__main__":
    if len(sys.argv)!=6:raise SystemExit("trim-cuff.py ORIGINAL REFINED DERIVED REPORT TAG")
    process(*map(Path,sys.argv[1:5]),sys.argv[5])
