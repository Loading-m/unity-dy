#!/usr/bin/env python3
"""Repair three orphaned cloth vertices of the two inspected Studio GLBs.

Use only the exact original exports. Preserve the files in place. The Mixamo rig
is complete, but Studio supplied one dangling identity joint to cover skinning
holes. Copy the nearest valid same-triangle binding and unpack the buffers. No
resampling, geometry edits, texture conversion or new animation is performed.
"""
import argparse
import copy
import hashlib
import json
import math
from pathlib import Path
import runpy
import struct

HERE = Path(__file__).resolve()
GLB = runpy.run_path(str(HERE.with_name("verify-roster.py")))["GLB"]
# Zhao: a tiny isolated triangle at the front fauld centred between the knees.
# Yan: one point on the thigh panel. All six adjacent triangles follow LeftUpLeg.
PAIRS = {
    "79966ef0b4e2106364dadbca8f3b2d49a774163c6fe00a7d19ee05b893f8291e":
        ("Blade", {912: 913, 914: 913}, "RightUpLeg"),
    "57f3b0fb638fae51021b131770d4b094705bb5fd0fd878c5cadda5651b4b2224":
        ("Bow", {7839: 7835}, "LeftUpLeg"),
}


def require(ok, why):
    if not ok:
        raise ValueError(why)


def digest(data):
    return hashlib.sha256(data).hexdigest()


def chunk(data, kind):
    return struct.pack("<I4s", len(data), kind) + data


def normalize(raw):
    signature = digest(raw)
    require(signature in PAIRS, "No inspected binding for this source")
    role, patch, major = PAIRS[signature]
    g = GLB(raw)
    obj = copy.deepcopy(g.doc)
    skin, = obj["skins"]
    nodes = obj["nodes"]
    names = [nodes[i]["name"] for i in skin["joints"]]
    dummy = len(names) - 1
    require(dummy == 65 and skin["joints"][-1] == dummy and names[-1] == "neutral_bone"
            and len(g.rig()) == 66 and all(n.startswith("mixamorig:") for n in names[:-1]),
            "Expected a full Mixamo rig plus precisely one neutral leaf")
    require(len(nodes) == 68 and nodes[67]["children"] == [66, 64, 65]
            and nodes[66].get("skin") == 0 and obj["scenes"][0]["nodes"] == [67]
            and not nodes[dummy].get("children") and not obj.get("animations"),
            "Unexpected skeleton or scene graph")
    joints, weights = (obj["accessors"][g.attributes[k + "_0"]] for k in ("JOINTS", "WEIGHTS"))
    bind = obj["accessors"][skin["inverseBindMatrices"]]
    require(all(a["componentType"] == 5121 and a["type"] == "VEC4" and
                not a.get("byteOffset") for a in (joints, weights)), "Unexpected encodings")
    require(bind["count"] == 66 and bind["type"] == "MAT4" and bind["componentType"] == 5126
            and not bind.get("byteOffset"), "Unexpected inverse binds")
    views = [bytearray(g.view(i)) for i in range(len(obj["bufferViews"]))]
    ji = views[joints["bufferView"]]
    wi = views[weights["bufferView"]]
    ids = sorted({i // 4 for i, v in enumerate(ji) if v == dummy})
    require(ids == sorted(patch), "Neutral binding differs from the inspected copy")
    evidence = []
    for vertex, donor in patch.items():
        v = slice(4*vertex, 4*vertex + 4)
        d = slice(4*donor, 4*donor + 4)
        require(ji[v][0] == dummy and wi[v][0] == 255 and
                names[ji[d][0]] == "mixamorig:" + major and sum(wi[d]) == 255, "Unexpected donor")
        neighbours = {u for i in range(0, len(g.indices), 3)
                      if vertex in g.indices[i:i+3] for u in g.indices[i:i+3] if u not in patch}
        def distance(i):
            return math.dist(g.positions[3*i:3*i+3], g.positions[3*vertex:3*vertex+3])
        require(donor == min(neighbours, key=distance) and distance(donor) < .02,
                "Reference is not the closest valid adjacent weight")
        ji[v], wi[v] = ji[d], wi[d]
        evidence.append(dict(vertex=vertex, neighbour=donor, distance=distance(donor),
                             joints=list(ji[v]), weights_u8=list(wi[v])))
    require(max(ji) < dummy, "Unresolved skin weight")
    views[bind["bufferView"]] = views[bind["bufferView"]][:-64]
    bind["count"] -= 1
    skin["joints"].pop()
    del nodes[dummy]
    nodes[66]["children"] = [65, 64]
    obj["scenes"][0]["nodes"] = [66]
    # Leave remaining IDs, bind matrices and buffers in their original order.
    for field in ("extensionsUsed", "extensionsRequired"):
        obj[field].remove("EXT_meshopt_compression")
    blob = bytearray()
    for view, content in zip(obj["bufferViews"], views):
        if "extensions" in view:
            require(list(view["extensions"]) == ["EXT_meshopt_compression"], "Unexpected extension")
            del view["extensions"]
        view.update(buffer=0, byteOffset=len(blob), byteLength=len(content))
        blob.extend(content)
        blob.extend(b"\0" * (-len(blob) % 4))
    obj["buffers"] = [dict(byteLength=len(blob))]
    header = json.dumps(obj, ensure_ascii=False, separators=(",", ":")).encode()
    header += b" " * (-len(header) % 4)
    body = chunk(header, b"JSON") + chunk(blob, b"BIN\0")
    result = struct.pack("<4sII", b"glTF", 2, len(body)+12) + body
    test = GLB(result)
    require(test.rig() == set(names[:-1]) and g.positions == test.positions and
            g.uv == test.uv and g.indices == test.indices and g.color == test.color,
            "Rest pose, UV, topology, texture or Mixamo joint set mismatch")
    for i, content in enumerate(views):
        require(content == test.view(i), "Repacking changed payload")
        if i not in (joints["bufferView"], weights["bufferView"], bind["bufferView"]):
            require(test.view(i) == g.view(i), "Unexpected buffer change")
    report = dict(source_sha256=signature, skin_sha256=digest(result),
                  normalizer_sha256=digest(HERE.read_bytes()), neutral_vertices=len(ids),
                  changed_vertices=ids, influence_proof=evidence, triangles=len(test.indices)//3,
                  joints_before=66, joints_after=65, albedo_sha256=digest(g.color))
    return role, result, report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--check", action="store_true", help="Verify existing files without writing")
    args = parser.parse_args()
    original = args.source
    role, result, report = normalize(original.read_bytes())
    require(original.name == role+"_Source.glb", "Expected a Studio original")
    outputs = {role+"_Skin.glb": result,
               "neutral-audit.json": (json.dumps(report, indent=2, ensure_ascii=False)+"\n").encode()}
    for name, content in outputs.items():
        target = original.with_name(name)
        require(not target.is_symlink(), "Do not use a link for output")
        if args.check or target.exists():
            require(target.read_bytes() == content, "Mismatched existing "+name)
        else:
            with target.open("xb") as f:
                f.write(content)
    print(original.parent.name, report["changed_vertices"], "65 bones, geometry and textures unchanged")


if __name__ == "__main__":
    main()
