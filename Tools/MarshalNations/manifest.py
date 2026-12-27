"""List the reviewed, relocatable assets. No editor, install or filesystem search."""
from argparse import ArgumentParser
from hashlib import sha256
from pathlib import Path
import json

root = Path(__file__).resolve().parents[2]
assets = Path("Game/Assets")
countries = ("Qi","Chu","Yan","Zhao")
files = []
def check(rel):
    path = root / rel
    if not path.is_file() or path.is_symlink() or path.resolve() != path or not path.stat().st_size:
        raise ValueError("Missing or redirected input: " + str(rel))
    return path

def add(rel):
    check(rel)
    files.append(Path(rel))

def asset(rel):
    if rel.suffix:
        add(rel)
    add(str(rel)+".meta")

def digest(rel):
    h = sha256()
    with check(rel).open("rb") as f:
        for block in iter(lambda:f.read(1048576), b""):
            h.update(block)
    return h.hexdigest()

def scripts():
    for name in ["README.md","refine.sh","editor.sh","trim-cuff.py","extend-chu.py","export-pbr.py","blend-pbr.py","evidence.py","manifest.py"]:
        add(Path("Tools/MarshalNations") / name)
    for suffix in ("", ".Nations", ".Proof", ".Pikes", ".Saddle"):
        asset(assets / "Editor" / ("MarshalBody"+suffix+".cs"))
    for name in ("MarshalNations","MountedBodyRig","MountedCombat","MountedLegion","MountedPikes","PalaceGuard"):
        asset(assets / "Scripts/Presentation" / (name+".cs"))

def generals():
    art = assets / "Art/MarshalNations"
    asset(art)
    asset(assets / "Resources/Siege/MarshalNations.asset")
    for nation in countries[:-1]:
        dest = art / nation
        asset(dest)
        for name in ("Marshal.fbx","MarshalArmour.mat","MarshalSeat.prefab","MarshalSeatedBack.asset",
                     "Albedo.png","Normal.png","MetallicGloss.png"):
            asset(dest / name)

def source():
    for nation in countries[:-1]:
        src = Path("AssetsSource/Models/Characters") / ("Marshal_"+nation+"_v01")
        add(src / "provenance.json")
        provenance = json.loads(check(src/"provenance.json").read_text())
        for group, names in [
            ("input", ("Marshal_Source.glb","Marshal_PBR.glb")),
            ("output", ("Marshal.fbx","Marshal.blend","Albedo.png","Normal.png","MetallicGloss.png","geometry.json","cuff-audit.json"))
        ]:
            for name in names:
                add(src / name)
                if provenance[group][name] != digest(src / name):
                    raise ValueError("Source changed: " + str(src / name))

def riders():
    art = assets / "Art/MountedPikes"
    asset(art)
    asset(assets / "Resources/Siege/MountedPikes.asset")
    for nation in countries:
        dest = art / nation
        asset(dest)
        asset(dest / "Rider.prefab")
        asset(dest / "Rider.mat")

def shared():
    # Dependency fingerprints only. Never overwrite the legion's VAT resources.
    for nation in countries:
        src = assets / "Art/NationalArmy" / (nation+"_Pike")
        asset(src)
        asset(src/"Pike.fbx")
        asset(src/"Albedo.png")

parts = {"scripts":scripts,"generals":generals,"source":source,"riders":riders,"shared":shared}
parser=ArgumentParser(description=__doc__)
parser.add_argument("--part",choices=tuple(parts), help="shared is only for dependency verification")
parser.add_argument("--hash",action="store_true",help="write SHA-256 and relative name")
args=parser.parse_args()
if args.part:
    parts[args.part]()
else:
    scripts()
    generals()
    source()
    riders()
if len(set(files))!=len(files):
    raise ValueError("Duplicate manifest entry")
for item in sorted(files):
    print((digest(item)+"  " if args.hash else "")+str(item))
