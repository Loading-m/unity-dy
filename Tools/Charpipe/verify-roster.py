#!/usr/bin/env python3
"""Offline audit of the five local v01 characters. Requires Python 3.10+, Pillow, zstd and local Node/Charpipe.
No DCC, remote calls, credentials or network. The report uses an allowlist.
Run from anywhere. Exit 1 on an inconsistency, 2 on a missing dependency.
"""
import array
from dataclasses import dataclass
import hashlib
import io
import json
import math
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import zlib

try:
    from PIL import Image, ImageChops
except ImportError:
    sys.exit("Pillow is required for pixel comparison.")

ROOT = Path(__file__).resolve().parents[2]
VERIFY = ROOT / 'Build/Verification'
REPORT = VERIFY / 'Roster.json'
ACTORS = ('Marshal', 'Blade', 'Pike', 'Bow', 'Warhorse')
VIEWS = ('front', 'left', 'back', 'right')
SIZE = [4096, 4096]
VERSION = 'Nexus-v2.0-20260801'


class Issue(ValueError):
    """Only fixed check labels may reach the final report."""


def require(ok, label):
    if not ok:
        raise Issue(label)


def digest(blob):
    return hashlib.sha256(blob).hexdigest()


def read(path):
    require(path.resolve().is_relative_to(ROOT) and path.is_file(), 'missing_or_external_local_file')
    return path.read_bytes()


def nums(kind, data):
    result = array.array(kind)
    result.frombytes(data)
    if sys.byteorder != 'little':
        result.byteswap()
    return result


@dataclass
class Node:
    tag: bytes
    props: list
    kids: list

    def all(self, tag):
        return [n for n in self.kids if n.tag == tag]

    def one(self, tag):
        n, = self.all(tag)
        return n

    def value(self, tag):
        value, = self.one(tag).props
        return value

    def name(self):
        return self.props[1].split(b'\x00\x01')[0].decode('utf8')


def fbx(data):
    # Blender 7.4 binary FBX only. Never resolve an embedded path or run a plugin.
    require(data.startswith(b'Kaydara FBX Binary  \0\x1a\0') and
            struct.unpack_from('<I', data, 23)[0] == 7400, 'fbx_header')
    f = io.BytesIO(data)
    f.seek(27)

    def u32():
        return struct.unpack('<I', f.read(4))[0]

    def prop():
        t = f.read(1).decode('ascii')
        if t in 'SR':
            return f.read(u32())
        if t in 'fdlibc':
            n, encoding, length = struct.unpack('<III', f.read(12))
            require(n < 10_000_000 and encoding in (0, 1), 'fbx_array_header')
            raw = f.read(length)
            if encoding:
                raw = zlib.decompress(raw)
            a = nums({'l': 'q', 'c': 'b'}.get(t, t), raw)
            require(len(a) == n, 'fbx_array_size')
            return a
        fmt = struct.Struct('<' + {'L':'q','D':'d','I':'i','Y':'h','C':'?','F':'f'}[t])
        return fmt.unpack(f.read(fmt.size))[0]

    def nodes(end):
        result = []
        while f.tell() < end:
            stop, count, size, length = struct.unpack('<IIIB', f.read(13))
            if stop == 0:
                break
            require(f.tell() <= stop <= end, 'fbx_node_bounds')
            tag = f.read(length)
            start = f.tell()
            args = [prop() for _ in range(count)]
            require(f.tell()-start == size, 'fbx_property_size')
            children = nodes(stop)
            require(f.tell() == stop, 'fbx_child_bounds')
            result.append(Node(tag, args, children))
        return result
    return Node(b'root', [], nodes(len(data))).one(b'Objects')

# Decode only embedded EXT_meshopt views with the pinned local Charpipe dependency.
# No URLs, file names, model metadata or module names from inputs are executed.
DECODE = """
import {MeshoptDecoder as decoder} from 'meshoptimizer';
import fs from 'node:fs';
await decoder.ready;
const input=fs.readFileSync(0), length=input.readUInt32LE(12);
const doc=JSON.parse(input.subarray(20,20+length)), bin=input.subarray(28+length);
const out=Buffer.alloc(doc.buffers[1].byteLength);
for(const view of doc.bufferViews) {
    if(view.buffer!==1) continue;
    const e=view.extensions.EXT_meshopt_compression;
    if(e.buffer!==0 || e.count*e.byteStride!==view.byteLength) throw Error();
    const start=e.byteOffset||0, offset=view.byteOffset||0;
    decoder.decodeGltfBuffer(out.subarray(offset,offset+view.byteLength),e.count,e.byteStride,
        bin.subarray(start,start+e.byteLength),e.mode,e.filter);
}
process.stdout.write(out);
"""


class GLB:
    """Read just the embedded single-primitive GLB profile used in this roster."""

    def __init__(self, data):
        magic, version, length, size, chunk = struct.unpack_from('<4s4I', data)
        require((magic, version, length, chunk) == (b'glTF', 2, len(data), 0x4e4f534a), 'glb_header')
        self.doc = doc = json.loads(data[20:20+size])
        bin_len, chunk = struct.unpack_from('<II', data, 20+size)
        self.bin = data[28+size:]
        require(chunk == 0x004e4942 and len(self.bin) == bin_len and
                len(doc['buffers']) in (1,2) and all('uri' not in v for v in doc['buffers']), 'glb_payload')
        self.buffers = [self.bin]
        if len(doc['buffers']) == 2:
            size = doc['buffers'][1]['byteLength']
            require(0 < size < 64*1024**2, 'meshopt_size')
            home = os.getenv('FENGHUO_CHARPIPE_HOME', Path.home()/'.local/share/fenghuo/charpipe')
            result = subprocess.run(['node','--input-type=module','-e',DECODE], cwd=home, input=data,
                                    capture_output=True, timeout=20)
            require(result.returncode==0 and len(result.stdout)==size, 'offline_meshopt_decode')
            self.buffers.append(result.stdout)
        require(not doc.get('animations'), 'animation_in_static_source')
        mesh, = doc['meshes']
        self.primitive, = mesh['primitives']
        require(self.primitive.get('mode', 4) == 4 and self.primitive.get('material') == 0, 'glb_primitive')
        self.material, = doc['materials']
        self.attributes = self.primitive['attributes']
        self.indices = self.values(self.primitive['indices'], 'SCALAR')
        self.positions = self.values(self.attributes['POSITION'], 'VEC3')
        self.uv = self.values(self.attributes['TEXCOORD_0'], 'VEC2')
        require(len(self.indices)%3 == 0 and max(self.indices) < self.count and
                len(self.uv) == self.count * 2 and all(map(math.isfinite, self.uv)), 'glb_index_uv')
        self.color = self.texture(self.material['pbrMetallicRoughness']['baseColorTexture'])

    @property
    def count(self):
        return len(self.positions)//3

    def view(self, index):
        ref = self.doc['bufferViews'][index]
        start = ref.get('byteOffset', 0)
        buf = self.buffers[ref['buffer']][start:start+ref['byteLength']]
        require(len(buf) == ref['byteLength'], 'glb_range')
        return buf

    def texture(self, channel):
        index = self.doc['textures'][channel['index']]['source']
        return self.view(self.doc['images'][index]['bufferView'])

    def values(self, index, shape):
        a = self.doc['accessors'][index]
        ref = self.doc['bufferViews'][a['bufferView']]
        fmt = {5121:'B', 5123:'H', 5125:'I', 5126:'f'}[a['componentType']]
        n = {'SCALAR':1, 'VEC2':2, 'VEC3':3, 'VEC4':4}[shape]
        stride = struct.calcsize('<'+fmt)*n
        require(a['type'] == shape and ref.get('byteStride', stride) == stride and
                'sparse' not in a, 'glb_accessor')
        off = a.get('byteOffset', 0)
        size = a['count']*stride
        raw = self.view(a['bufferView'])[off:off+size]
        require(len(raw) == size, 'glb_accessor_size')
        return nums(fmt, raw)

    def rig(self):
        skin, = self.doc['skins']
        names = [self.doc['nodes'][j]['name'] for j in skin['joints']]
        joints = self.values(self.attributes['JOINTS_0'], 'VEC4')
        weights = self.values(self.attributes['WEIGHTS_0'], 'VEC4')
        require(len(names) == len(set(names)) and len(weights) == len(joints) == self.count*4
                and max(joints) < len(names) and min(weights)>=0, 'glb_skin_indices')
        target = 255 if weights.typecode == 'B' else 1
        require(all(abs(sum(weights[i:i+4])/target-1)<.005 for i in range(0,len(weights),4)),
                'glb_skin_normalization')
        return set(names)

def check_ledger(j, name, unit, seen):
    t = j['tasks']
    horse = name == 'Warhorse'
    require(j['recipe'] == unit, 'recipe')
    expected = {'generate': ('multiview_to_model', 'multiview_to_model'),
                'rig': ('rig_model', 'rig_model'), 'export': ('export_model', 'export_model')}
    if name == 'Marshal':
        expected.update(pbr=('generate_pbr','pbr'), pbrexport=('export_model','export_model'))
    for stage,(tool,kind) in expected.items():
        q = t[stage]
        require(q['status']=='success' and q['tool']==tool and q['task_type']==kind
                and q['model_family']=='smart_mesh', 'task_status_or_tool')
        for field in ['task_id','idempotency_key']:
            require(q[field] and q[field] not in seen, 'missing_or_duplicate_task_reference')
            seen.add(q[field])
        if kind=='export_model':
            require(q['params']['format']=='glb' and q['params']['texture_size']==4096
                    and q['export_id'] and q['export_id'] not in seen, 'export_contract')
            seen.add(q['export_id'])
        else:
            value, = q['model_ids']
            require(value and value not in seen, 'missing_or_duplicate_asset')
            seen.add(value)
    gen = t['generate']
    require(gen['params']==dict(family='smart_mesh',model_version=VERSION,quad=False,
            face_limit=20000,texture=True,texture_quality='detailed') and
            gen['model_version']==VERSION,'smart_mesh_recipe')
    params = t['rig']['params']
    require(params['topology']==('quadruped' if horse else 'biped') and
            (horse or params['spec']=='mixamo'), 'rig_topology')
    require(t['export']['params']['name']=='Fenghuo_'+unit, 'export_name')
    links = [('generate','rig'),('rig','export')]
    if name=='Marshal':
        links.extend([('generate','pbr'), ('pbr','pbrexport')])
    require(all(t[a]['model_ids'][0]==t[b]['params']['source_model_id'] for a,b in links),
            'generation_parent_links')
    old = t.get('pbr-on-rig')
    if old:
        require(name=='Marshal' and old['status']=='rejected_invalid_arguments'
                and old['params']['source_model_id']==t['rig']['model_ids'][0],
                'unresolved_pbr_attempt')
    require(set(t) == set(expected) | ({'pbr-on-rig'} if old else set()), 'unexpected_tasks')
    return {'family':'smart_mesh','version':VERSION,'face_limit':20000,'texture':'detailed',
            'rig':'quadruped' if horse else 'biped_mixamo', 'successful_stages':len(expected),
            'historical_rejected_rig_pbr':bool(old), 'parent_links':len(links)}


def views(folder, ledger):
    recorded = json.loads(read(folder/'review.json'))['sha256']
    for path, expected in recorded.items():
        evidence = (ROOT/path).resolve()
        require(any(evidence.is_relative_to(p) for p in [folder, VERIFY/'Workflow']),
                'review_path_scope')
        require(digest(read(evidence))==expected, 'review_reference_hash')
    require(set(ledger)==set(VIEWS) and len(set(ledger.values()))==4, 'four_unique_views')
    sizes = set()
    for key in VIEWS:
        p = folder/(key+'.png')
        data = read(p)
        require(digest(data)==ledger[key]==recorded[p.relative_to(ROOT).as_posix()],
                'view_fingerprint')
        with Image.open(io.BytesIO(data)) as im:
            require(im.format=='PNG' and min(im.size)>0, 'view_png')
            sizes.add(im.size)
            im.verify()
    require(len(sizes)==1, 'view_dimensions')
    dimensions = sizes.pop()
    preflight = VERIFY/'Workflow' if folder.name=='Marshal_v01' else folder
    summaries = [preflight/'views.json']
    if folder.name!='Warhorse_v01':
        summaries.append(preflight/('marshal-plan.txt' if folder.name=='Marshal_v01' else 'plan.txt'))
    for path in summaries:
        require(path.relative_to(ROOT).as_posix() in recorded, 'unreviewed_preflight')
        text = read(path).decode('utf8')
        view_check, _ = json.JSONDecoder().raw_decode(text[text.index('{'):])
        rows = view_check['views']
        require(len(rows)==4 and not view_check['warnings'] and
                {v['view']:v['sha256'] for v in rows}==ledger and
                all((v['width'],v['height'])==dimensions for v in rows), 'view_preflight_mismatch')
    return {'dimensions':list(dimensions),'files':4,'review_hashes_checked':len(recorded),
            'nested_preflight_hashes':4*len(summaries),
            'sha256':{k:digest(read(folder/(k+'.png'))) for k in VIEWS}}


def png(raw):
    im = Image.open(io.BytesIO(raw))
    require(im.format=='PNG' and list(im.size)==SIZE, 'texture_format')
    im.load()
    return im


def equal_pixels(a,b):
    return a.mode==b.mode and a.size==b.size and all(hi==0 for lo,hi in
            ImageChops.difference(a,b).getextrema())


def pbr(source, extra, t, load):
    require(t['pbrexport']['task_id'] in json.dumps(extra.doc), 'pbr_export_reference')
    require(extra.indices==source.indices and extra.uv==source.uv and extra.color==source.color,
            'pbr_atlas_or_corners')
    def original(ref):
        return Image.open(io.BytesIO(extra.texture(ref))).convert('RGB')
    normals = original(extra.material['normalTexture'])
    require(equal_pixels(normals,png(load('Normal.png')).convert('RGB')), 'normal_pixels')
    channels = original(extra.material['pbrMetallicRoughness']['metallicRoughnessTexture'])
    saved = png(load('MetallicGloss.png'))
    require(saved.mode=='RGBA', 'metallic_alpha')
    s = saved.split()
    require(ImageChops.difference(channels.getchannel('B'),s[0]).getextrema()==(0,0)
            and s[1].getextrema()==s[2].getextrema()==(0,0)
            and ImageChops.difference(ImageChops.invert(channels.getchannel('G')),s[3]).getextrema()==(0,0),
            'metallic_smoothness_pixels')


def inspect_fbx(data, name, geo, ref):
    body = fbx(data)
    horse = name=='Warhorse'
    mesh = body.one(b'Geometry')
    vertices = mesh.value(b'Vertices')
    indices = mesh.value(b'PolygonVertexIndex')
    uv = mesh.one(b'LayerElementUV')
    coords, corners = uv.value(b'UV'), uv.value(b'UVIndex')
    require(len(vertices)==3*ref.count and len(indices)==len(ref.indices)==len(corners)
            and all(v == (~i if k%3==2 else i) for k,(i,v) in enumerate(zip(ref.indices,indices))),
            'fbx_face_indices')
    delta = max(math.dist((vertices[i],vertices[i+2],-vertices[i+1]),ref.positions[i:i+3])
                for i in range(0,len(vertices),3))
    require(delta<1e-5, 'fbx_vertex_positions')
    require(min(corners)>=0 and max(corners)*2+1<len(coords) and all(
            abs(coords[k*2]-ref.uv[i*2])<1e-6 and abs(1-coords[k*2+1]-ref.uv[i*2+1])<1e-6
            for i,k in zip(ref.indices,corners)), 'fbx_corner_uv')
    require(body.one(b'Material').name()==name+'Lamellar' and
            body.one(b'Texture').value(b'RelativeFilename')==b'Albedo.png', 'fbx_material')
    objects = body.all(b'Model')
    require(sum(n.props[-1]==b'Mesh' for n in objects)==1, 'fbx_mesh_count')
    limbs = {n.props[0]:n.name() for n in objects if n.props[-1]==b'LimbNode'}
    clusters = [n for n in body.all(b'Deformer') if n.props[-1]==b'Cluster']
    joints = geo['joints']
    require(set(joints)==set(limbs.values())==set(c.name() for c in clusters)==ref.rig()
            and len(limbs)==len(clusters)==geo['bones'], 'fbx_joint_names')
    poses = {n.value(b'Node'):n.value(b'Matrix') for n in body.one(b'Pose').all(b'PoseNode')}
    def blender_xyz(v):
        return (v[0],-v[2],v[1])
    pose_error = max(math.dist(blender_xyz(poses[k][12:15]),joints[v]) for k,v in limbs.items())
    require(pose_error<2e-5,'fbx_bind_pose')
    weights = [[] for _ in range(ref.count)]
    for cluster in clusters:
        if not cluster.all(b'Indexes'):
            continue
        ids, values = cluster.value(b'Indexes'),cluster.value(b'Weights')
        require(len(ids)==len(values) and all(0<=i<ref.count for i in ids), 'fbx_cluster_indices')
        for k,w in zip(ids,values):
            require(0<=w<=1.00001,'fbx_cluster_weight')
            weights[k].append(w)
    peak = max(sum(w>1e-4 for w in ws) for ws in weights)
    require(peak<=4 and all(abs(sum(ws)-1)<.001 for ws in weights),'fbx_weight_normalization')
    if horse:
        markers = {'Saddle','Stirrup_L','Stirrup_R','Bit_L','Bit_R'}
        require(set(geo['markers'])==markers and geo['facing']=='-Y','horse_marker_set')
        values = {n.name():blender_xyz(p.props[4:]) for n in objects if n.name() in markers
                  for p in n.one(b'Properties70').all(b'P') if p.props[0]==b'Lcl Translation'}
        require(all(math.dist(values[k],v)<2e-5 for k,v in geo['markers'].items()),'horse_tack_position')
        require(abs((max(vertices[2::3])-min(vertices[2::3]))*geo['scale']-geo['height'])<1e-4,
                'horse_height')
        require(all(f'tripo::{leg}_{side}_Limb_{j}' in joints for leg in range(2)
                    for side in ['Left','Right'] for j in range(4+leg)), 'horse_limb_chains')
    else:
        require({'socket_hand_L','socket_hand_R'}<=set(joints) and
                joints['mixamorig:LeftHand'][0]>joints['mixamorig:RightHand'][0], 'hand_sockets')
        require(abs(min(vertices[2::3])-geo['feet'])<1e-5 and abs(max(vertices[2::3])-geo['top'])<1e-5,
                'fbx_vertical_extent')
    return {'max_position_delta':delta,'max_bind_pose_delta':pose_error,
            'max_influences':peak,'uv_corners_compared':len(corners),
            'tack_markers':5 if horse else 0,'hand_sockets':0 if horse else 2}

def audit(name, seen):
    horse = name=='Warhorse'
    unit = name+'_v01'
    folder = ROOT/'AssetsSource/Models'/('Warhorse' if horse else 'Characters')/unit
    pictures = ROOT/'AssetsSource/Views'/unit
    unity = ROOT/'Game/Assets/Art'/(name+'V01' if name in ('Marshal','Warhorse')
                                   else 'FieldArmy/'+name)
    files = {}

    def load(filename):
        data = read(folder/filename)
        files[filename] = digest(data)
        return data

    ledger = json.loads(load('studio.json'))
    tasks = ledger['tasks']
    source = check_ledger(ledger,name,unit,seen)
    inputs = views(pictures,ledger['views'])
    raw = load(name+'_Source.glb')
    require(digest(raw)==ledger['source_sha256'],'source_sha256')
    gl = GLB(raw)
    require(tasks['export']['task_id'] in json.dumps(gl.doc), 'glb_export_provenance')
    geo = json.loads(load('geometry.json'))
    require(geo['tris']==len(gl.indices)//3 and 0<geo['tris']<=(22500 if horse else 22000),
            'triangle_count')
    require(geo['albedo' if horse else 'image']==SIZE, 'geometry_map_dimensions')
    if not horse:
        require(geo['mesh'] in [v.get('name') for v in gl.doc['nodes']]
                and any(m[1]==SIZE for m in geo['maps']), 'geometry_source_mesh')
    src_rig = gl.rig()
    require(len(src_rig)==(39 if horse else 65) and src_rig<=set(geo['joints']), 'glb_joint_mapping')
    ref = gl
    if not horse:
        data = read(VERIFY/unit/'Refined.glb')
        files['Refined.glb']=digest(data)
        ref = GLB(data)
        require(ref.color==gl.color and len(ref.indices)==len(gl.indices)
                and all(gl.uv[i*2:i*2+2]==ref.uv[k*2:k*2+2] for i,k in zip(gl.indices,ref.indices)),
                'refinement_albedo_or_corner_uv')
    require(ref.count==geo['vertices' if horse else 'verts'], 'refined_vertex_count')

    albedo = png(load('Albedo.png'))
    require(equal_pixels(Image.open(io.BytesIO(gl.color)).convert('RGB'), albedo.convert('RGB')),
            'glb_albedo_pixels')
    unity_files = [name+'.fbx','Albedo.png']
    if name=='Marshal':
        raw = load(name+'_PBR.glb')
        require(digest(raw)==ledger['pbr_sha256'],'pbr_sha256')
        pbr(gl,GLB(raw),tasks,load)
        unity_files.extend(['Normal.png','MetallicGloss.png'])

    # Match the exact compressed .blend and its packed source pixels. This is a
    # structural check of the container, not a DCC re-import or render.
    packed = load(name+'.blend')
    proc = subprocess.run(['zstd','-qdc'],input=packed,capture_output=True,timeout=20)
    blend = proc.stdout
    mesh = 'WarhorseSkin' if horse else geo['mesh']
    require(proc.returncode==0 and blend.startswith(b'BLENDER') and mesh.encode() in blend
            and b'Albedo.png' in blend and gl.color in blend and
            all(k.encode() in blend for k in geo['joints']), 'blend_mesh_bones_or_packed_texture')
    lineup = json.loads(read(VERIFY/'Lineup/lineup.json'))[name]
    require(files[name+'.blend']==lineup['source'] and files['Albedo.png']==lineup['albedo']
            and geo['tris']==lineup['faces'], 'lineup_fingerprint_or_faces')
    fbx_checks = inspect_fbx(load(name+'.fbx'),name,geo,ref)
    for filename in unity_files:
        require(digest(read(unity/filename))==files[filename],'unity_source_copy_hash')
    return dict(status='pass',production=source,views=inputs,sha256=files,
                source_vertices=gl.count,final_vertices=ref.count,triangles=geo['tris'],
                source_bones=len(src_rig),final_bones=len(geo['joints']),fbx=fbx_checks,
                lineup_hashes_checked=2,unity_source_copies=unity_files,
                matching_texture_pixels=unity_files[1:],source_hashes_checked=2 if name=='Marshal' else 1)


def main():
    if not shutil.which('zstd') or not shutil.which('node'):
        print('Missing offline dependency: zstd or node.')
        return 2
    seen = set()
    roster = {}
    for name in ACTORS:
        try:
            roster[name] = audit(name,seen)
        except Issue as exc:
            roster[name] = {'status':'fail','check':str(exc)}
        except Exception as exc:
            # Never include exception details, provider payloads, filenames from
            # records, subprocess output, object handles, URLs or task IDs.
            roster[name] = {'status':'fail','check':'malformed_local_input',
                            'category':type(exc).__name__}
        print(name,roster[name]['status'],roster[name].get('check',''))
    passed = [v for v in roster.values() if v['status']=='pass']
    totals = {'passed':len(passed),'expected':len(ACTORS),
              'views':sum(v['views']['files'] for v in passed),
              'review_hashes':sum(v['views']['review_hashes_checked'] for v in passed),
              'nested_preflight_hashes':sum(v['views']['nested_preflight_hashes'] for v in passed),
              'glb_hashes':sum(v['source_hashes_checked'] for v in passed),
              'lineup_hashes':sum(v['lineup_hashes_checked'] for v in passed),
              'unity_copy_hashes':sum(len(v['unity_source_copies']) for v in passed),
              'pixel_comparisons':sum(len(v['matching_texture_pixels']) for v in passed),
              'joints':sum(v['final_bones'] for v in passed),
              'triangles':sum(v['triangles'] for v in passed),
              'fbx_corners':sum(v['fbx']['uv_corners_compared'] for v in passed)}
    passed_all = len(passed)==len(ACTORS)
    result = dict(status='pass' if passed_all else 'fail', scope='offline-v01', totals=totals,
        limits=['Checks local provenance records only. No live account, cost, terms or privacy audit.',
                'View identity and direction use reviewed hashes. No visual quality decision.',
                'No Blender, Unity, runtime, retargeting, movement or performance test.',
                'Blend check uses prior render hashes, decompression, mesh and joint labels, and the embedded albedo.',
                'Listed SHA-256 values without a prior independent record are current fingerprints only.'],
        characters=roster)
    REPORT.write_text(json.dumps(result,indent=2,ensure_ascii=False)+'\n')
    print('Roster',json.dumps(totals))
    return 0 if passed_all else 1


if __name__=='__main__':
    sys.exit(main())

