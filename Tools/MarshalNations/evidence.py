"""Write reproducible local evidence without copying account or task metadata."""
from pathlib import Path
import hashlib, json, subprocess, sys
original, target, src = map(Path, sys.argv[1:4])
def digest(p):
    if p.stat().st_size == 0:
        raise ValueError(f"Empty {p.name}")
    return hashlib.sha256(p.read_bytes()).hexdigest()
def checks(base, names):
    return {n: digest(base/n) for n in names}
geo=json.loads((target/"geometry.json").read_text())
if not (0 < geo["tris"] <= 22000 and geo["bones"] >= 65 and
        {"socket_hand_R", "socket_hand_L", "mixamorig:Hips", "mixamorig:Head"} <= geo["joints"].keys()):
    raise ValueError("Unexpected topology or skeleton")
manifest=dict(source=original.name, recipe="Tripo Studio • stage3-refine • no forced triangle reduction",
              charpipe=subprocess.check_output(["git", "-C", str(src),"rev-parse","HEAD"], text=True).strip(),
              input=checks(original, ["Marshal_Source.glb","Marshal_PBR.glb"]),
              output=checks(target, sys.argv[4:]))
(target/"provenance.json").write_text(json.dumps(manifest,ensure_ascii=False,indent=2)+"\n")
print(original.name,geo["tris"],"triangles",geo["bones"],"bones",geo["image"])
