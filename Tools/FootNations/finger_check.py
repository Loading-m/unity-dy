from pathlib import Path
import sys, runpy, math,json,collections,sys
P=runpy.run_path(str(Path(__file__).resolve().parent/'prepare.py'))
for b in sys.argv[1:]:
    r=P['ROOT']/P['ASSETS']/b
    if not (r/'foot-report.json').exists(): continue
    rec=json.loads((r/'foot-report.json').read_text()); geo=json.loads((r/'geometry.json').read_text()); path=P['ROOT']/rec['evidencePath']/'Build/Verification'/(b.split('_')[0]+'_v01')
    g=P['AR']['GLB']((path/'Refined.glb').read_bytes()); J=g.values(g.primitive['attributes']['JOINTS_0'],'VEC4'); W=g.values(g.primitive['attributes']['WEIGHTS_0'],'VEC4'); names=[g.doc['nodes'][i]['name'].split(':')[-1] for i in g.doc['skins'][0]['joints']]
    p=[(g.positions[i],-g.positions[i+2],g.positions[i+1]) for i in range(0,len(g.positions),3)]
    pts={k.split(':')[-1]:v for k,v in geo['joints'].items()}
    arms=[x for s,x in pts.items() if 'Hand' in s]; hips=pts['Hips'];scale=geo['calibration']['projection']['factor']
    result=[]
    for i,v in enumerate(p):
        ws={names[J[k]]:W[k] for k in range(i*4,i*4+4) if W[k]>1e-6}
        fw=sum(w for n,w in ws.items() if 'Hand' in n)
        if not fw: continue
        lower=sum(w for n,w in ws.items() if n=='Hips' or 'Leg' in n or 'Foot' in n)
        if not lower: continue
        dist=scale*min(math.dist(v,h) for h in arms)
        result.append((i, round(dist*1000,1),round(fw,6),round(lower,6),[round(q,4) for q in v]))
    print(b,'mixed fingers/leg',len(result))
    if result:
        print('max finger',max(result,key=lambda v:v[2]),'nearest',min(result,key=lambda v:v[1]),'farthest',max(result,key=lambda v:v[1]))
    (path.parents[1]/'finger-check.json').write_text(json.dumps(result))
