"""Read-only supplementary QC after FBX round-trip. No writes to delivery data."""
from pathlib import Path
import sys,runpy,json,math,collections,hashlib
dir=Path(__file__).resolve().parent
api=runpy.run_path(str(dir/'prepare.py'));root=api['ROOT'];GLB=api['AR']['GLB']
def check(b):
    folder=root/api['ASSETS']/b
    record=json.loads((folder/'foot-report.json').read_text())
    geo=json.loads((folder/'geometry.json').read_text())
    path=root/record['evidencePath']/'Build/Verification'/(b.split('_')[0]+'_v01')
    blob=(path/'Refined.glb').read_bytes()
    assert hashlib.sha256(blob).hexdigest()==geo['weightCorrection']['output_sha256']
    g=GLB(blob);names=[g.doc['nodes'][i]['name'].split(':')[-1] for i in g.doc['skins'][0]['joints']]
    p=[(g.positions[i],-g.positions[i+2],g.positions[i+1]) for i in range(0,len(g.positions),3)]
    pts={k.split(':')[-1]:v for k,v in geo['joints'].items()}
    J=g.values(g.primitive['attributes']['JOINTS_0'],'VEC4')
    W=g.values(g.primitive['attributes']['WEIGHTS_0'],'VEC4')
    ws=[{names[J[k]]:W[k] for k in range(i*4,i*4+4) if W[k]>1e-6} for i in range(len(p))]
    waist=pts['Hips']; W0=min(abs(pts[s+'Hand'][0]-waist[0]) for s in ('Left','Right'))
    legRise=waist[2]-.5*(pts['LeftLeg'][2]+pts['RightLeg'][2])
    upper=pts['Head'][2]+.46*(pts['HeadTop_End'][2]-pts['Head'][2])
    top=[i for i,v in enumerate(p) if v[2]>=upper]
    heads=collections.Counter(k for i in top for k in ws[i])
    def arm(i):
        return sum(w for s,w in ws[i].items() if any(a in s for a in ('Arm','Hand','Shoulder')))
    fingers=[x for k,x in pts.items() if 'Hand' in k and not k.startswith('socket_')]
    def mm(i):return round(min(math.dist(v,p[i]) for v in fingers)*geo['calibration']['projection']['factor']*1000,1)
    avoid=[i for i,v in enumerate(p) if -1.24<(v[2]-waist[2])/legRise<.25 and abs(v[0]-waist[0])<.64*W0 and arm(i)>.05]
    mapv={};ids=list(range(len(p)))
    def find(i):
        while ids[i]!=i:
            ids[i]=ids[ids[i]]; i=ids[i]
        return i
    def join(a,b):
        a,b=find(a),find(b)
        if a!=b:ids[max(a,b)]=min(a,b)
    for i,v in enumerate(p):join(i,mapv.setdefault(v,i))
    for t in range(0,len(g.indices),3):
        i,j,k=g.indices[t:t+3];join(i,j);join(i,k)
    islands=collections.defaultdict(list)
    for i in range(len(p)):islands[find(i)].append(i)
    exposed=[i for i,v in enumerate(p) if -1.4<(v[2]-waist[2])/legRise<.25 and abs(v[0]-waist[0])<.80*W0 and arm(i)>.001 and mm(i)>145]
    caps=collections.Counter(find(i) for i in top)
    def mix(i):
        return {'id':i, 'component':find(i),'mmToFinger':mm(i),'position':[round(t,4) for t in p[i]],'weights':{k:round(w,5) for k,w in ws[i].items()}}
    def desc(a):
        values=islands[a]
        return {'count':len(values),'min':list(map(lambda v:round(min(v),4),zip(*(p[k] for k in values)))), 'max':list(map(lambda v:round(max(v),4),zip(*(p[k] for k in values)))), 'headOnly':sum(ws[k].get('Head',0)>.99999 for k in values),'bones':dict(collections.Counter(s for k in values for s in ws[k]).most_common(8))}
    result={'batch':b,'source':record['identity']['source'],'refined':hashlib.sha256(blob).hexdigest(),'upperZ':upper,'crestSamples':len(top),'crestBones':dict(heads),'crestMinHeadWeight':min(ws[i].get('Head',0) for i in top),'crestMinHeadChainWeight':min(sum(w for n,w in ws[i].items() if n.startswith('Head')) for i in top),'crestIslands':{str(i):desc(i) for i in caps},'suspectHands':[mix(i) for i in avoid[:12]],'farArm':len(exposed),'farArmSamples':[mix(i) for i in exposed[:6]]}
    (path.parents[1]/'head-armor-review.json').write_text(json.dumps(result,indent=2)+'\n')
    print(b, 'upper',len(top), 'bones',heads, 'head minimum',result['crestMinHeadWeight'], 'chain',result['crestMinHeadChainWeight'],'islands',caps.most_common(9),'suspects',result['suspectHands'][:2],'far',len(exposed),result['farArmSamples'][:2])
for b in sys.argv[1:]:check(b)
