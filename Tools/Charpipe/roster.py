#!/usr/bin/env python3
"""Pack the Unity uniform renders into a self-contained local gallery. No external fetch."""
from pathlib import Path
from argparse import ArgumentParser
from concurrent.futures import ThreadPoolExecutor
import base64, json, shutil, struct, subprocess

tool = Path(__file__).resolve().parent
root = tool.parent.parent
countries = ('Qi', 'Chu', 'Yan', 'Zhao')
roles = ('Marshal', 'Blade', 'Pike', 'Bow', 'Leader', 'Cavalry')
views = ('face', 'front', 'action')

def main():
    parser = ArgumentParser(description=__doc__)
    parser.add_argument('--input', type=Path, default=root / 'Build/Verification/Uniforms')
    parser.add_argument('--out', type=Path, default=root / 'Docs/四国造型/四国军容.html')
    args = parser.parse_args()
    encode = shutil.which('cwebp')
    if not encode:
        parser.error('cwebp is required.')
    def pack(stem):
        path = args.input / (stem+'.png')
        with path.open('rb') as f:
            head = f.read(26)
        w = 756 if stem.endswith('face') else 1024
        if (head[:8] != b'\x89PNG\r\n\x1a\n' or
            struct.unpack('>II',head[16:24]) != (w,w) or head[25] != 6):
            raise ValueError('Unexpected PNG dimensions or missing alpha: '+str(path))
        # Encode native renders at full resolution, preserving transparency.
        payload = subprocess.check_output([encode,'-quiet','-q','94','-sharp_yuv','-alpha_q','100',
                                           '-m','5',str(path),'-o','-'])
        if len(payload)<4500:
            raise ValueError('Unexpectedly small render: '+str(path))
        return 'data:image/webp;base64,'+base64.b64encode(payload).decode('ascii')
    names = ['-'.join((c,r,v)) for c in countries for r in roles for v in views]
    with ThreadPoolExecutor(4) as pool:
        data = dict(zip(names,pool.map(pack,names)))
    if len(set(data.values())) != len(names):
        raise ValueError('Duplicate image in gallery')
    doc = (tool / 'roster.template.html').read_text(encoding='utf-8')
    # Place the first view in native HTML so offline previews without script
    # can still display every uniform. Reuse those exact bytes for the other views.
    labels = ('主将','刀盾兵','长枪兵','弓手','骑乘主将','轻骑兵')
    tones = (('#92d6a8','#406e57','#315e4d'),('#f1957d','#a34b39','#80443d'),
             ('#9cc3ef','#345d89','#486691'),('#f1bf70','#94602d','#856035'))
    styles = [f'--tint:{text};--banner:{band}66;--glow:{glow}' for text,band,glow in tones]
    nations = ''.join(f'<span class="nation" style="{styles[i]}">{country}国</span>'
                      for i,country in enumerate('齐楚燕赵'))
    rows = []
    for r,role in enumerate(roles):
        cards = []
        for i,country in enumerate(countries):
            name = f'{country}-{role}-face'
            alt = f'{"齐楚燕赵"[i]}国{labels[r]}'
            cards.append(f'<button type="button" class="soldier{" card" if r<4 else ""}" '
                         f'data-id="{4*r+i}" style="{styles[i]}" aria-label="查看{alt} · 面容">'
                         f'<img data-face="{name}" src="{data.pop(name)}" alt="{alt} · 面容" '
                         'draggable="false"></button>')
        rows.append(f'<section class="line" data-rank="{r}"{"" if r<4 else " hidden"}>'
                    f'<h2 class="ribbon">{labels[r]}</h2>{"".join(cards)}</section>')
    for key,value in (('<!-- NATION_BANNERS -->',nations),('<!-- PORTRAIT_ROWS -->',''.join(rows))):
        if doc.count(key)!=1:
            raise ValueError('Missing static roster slot: '+key)
        doc=doc.replace(key,value)
    placeholder = '/* BAKED_ROSTER */{}'
    if doc.count(placeholder)!=1:
        raise ValueError('Missing roster slot')
    doc = doc.replace(placeholder,json.dumps(data,separators=(',',':')))
    args.out.parent.mkdir(parents=True, exist_ok=True)
    tmp = args.out.with_name(args.out.name+'.tmp')
    tmp.write_text(doc,encoding='utf-8')
    tmp.replace(args.out)
    print(len(names),'full resolution views,',args.out.stat().st_size,'bytes ->',args.out)
if __name__ == '__main__':
    main()
