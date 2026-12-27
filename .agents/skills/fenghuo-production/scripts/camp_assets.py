#!/usr/bin/env python3
"""Offline attribution and integrity checks from four views to the saved Unity props."""
from pathlib import Path
from hashlib import sha256
from argparse import ArgumentParser
import json
import re
import struct
import sys

SITES = {"Command_v01": "CampCenter", "West_v01": "CampLeft", "East_v01": "CampRight"}


def require(value, what):
    if not value:
        raise ValueError(what)


def local(root, filename):
    p = root / filename
    require(p.is_file() and not p.is_symlink() and root.resolve() in p.resolve().parents,
            "Missing or non-local file " + str(filename))
    return p


def sha(file):
    h = sha256()
    with file.open("rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def load(root, name):
    return json.loads(local(root, name).read_text())


def guid(directory, filename):
    m = re.search(r"^guid: ([0-9a-f]{32})$", local(directory, filename + ".meta").read_text(), re.M)
    require(m, filename + " lacks a valid Unity GUID")
    return m[1]


def verify_site(root, assets, item, scene):
    source = root / "Source" / item
    refine = root / "Refine"
    dest = refine / "Deliver" / item
    art = assets / "Art/FieldCamps"
    name = SITES[item]
    journal = load(source, "studio.json")
    review = load(source, "review.json")
    check = load(source, "preflight.json")
    manifest = load(dest, "manifest.json")
    recipe = manifest["recipe"]
    cert = recipe["source"]
    require(recipe["item"] == item == cert["item"] == journal["recipe"], "Mismatched model batch")
    require(recipe["site"][0] == name, "Incorrect Unity object")
    require(sha(source / "studio.json") == cert["studio_sha256"], "Changed Studio receipt")
    require(sha(source / "review.json") == cert["review_sha256"], "Changed view audit")
    require(sha(local(source,"concept.png")) == journal["concept_sha256"] == cert["concept_sha256"], "Changed reference")
    hashes = set()
    checked = {v["view"]: v for v in check["views"]}
    require(not check["warnings"] and len(checked) == 4, "Unresolved Charpipe warning")
    for direction in ("front", "left", "back", "right"):
        view = journal["views"][direction]
        path = local(source, direction + ".png")
        digest = sha(path)
        require(view["file"] == review["input_files"][direction] == path.name and
                digest == view["sha256"] == review["verified_inputs"][direction] ==
                cert["verified_inputs"][direction]["sha256"] == checked[direction]["sha256"],
                "View mismatch for " + direction)
        hashes.add(digest)
    require(len(hashes) == 4, "Repeated views")
    gen, exp = [journal["tasks"][k] for k in ("generate", "export")]
    for job, role in ((gen,"model"),(exp,"export")):
        require(job["status"] == "success" and job["task_id"] and
                job["task_id"] == cert["generation_task" if role == "model" else "export_task"] and
                job["idempotency_key"] == cert[role + "_key"], "Unverified " + role + " task")
    g = gen["params"]
    require(g == cert["recipe"] and g["family"] == "smart_mesh" and g["model_version"].startswith("Nexus-v2.")
            and g["quad"] is False and g["pbr"] is True and g["texture"] is True and
            g["texture_quality"] == "detailed", "Generation parameters changed")
    require(exp["params"]["source_model_id"] == cert["model_id"] and cert["model_id"] in gen["model_ids"] and
            exp["export_id"] == cert["export_id"] and exp["params"]["texture_size"] == 4096,
            "Export is not from the approved model")
    raw = local(source, item + "_Studio.glb")
    require(sha(raw) == journal["model_sha256"] == cert["glb_sha256"], "Changed Studio original")
    for file, digest in recipe["scripts"].items():
        require(digest == sha(local(refine,file)), "Changed Blender script " + file)
    for file, digest in manifest["files"].items():
        require(sha(local(dest,file)) == digest, "Changed deliverable " + file)
    shape = load(dest,"geometry.json")
    placement = shape["placement"]
    trip = shape["fbx_roundtrip"]
    require(placement["horizontal_radius"] <= placement["radius_limit"] and
            trip["matched_corners"] == 3 * trip["triangles"] and trip["max_position_error_m"] < 1e-4
            and trip["max_uv_error"] < 1e-4 and trip["min_normal_cosine"] > .999,
            "Placement or Blender round-trip mismatch")
    material = local(art,name+".mat").read_text()
    require(guid(assets/"Shaders", "CampPBR.shader") in material, "Wrong camp shader")
    for suffix in (".fbx", "_Albedo.png", "_Normal.png", "_MetallicSmoothness.png"):
        file = name + suffix
        path = local(art, file)
        require(sha(path) == manifest["files"][file], "Unity input differs from Blender export " + file)
        if file.endswith(".png"):
            with path.open("rb") as f:
                require(struct.unpack(">2I",f.read(24)[16:24]) == (4096,4096), "Expected 4K " + file)
            require(guid(art,file) in material,"Texture is not bound " + file)
    require(guid(art,name+".fbx") in scene and guid(art,name+".mat") in scene and
            "m_Name: " + name in scene, "Saved yard does not contain the verified prop")
    print(f'OK {name}: 4 views · {trip["triangles"]:,} triangles · 3 × 4K · saved Unity scene')
    return cert["model_id"],gen["idempotency_key"],exp["idempotency_key"],journal["model_sha256"]


def main():
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=Path("AssetsSource/Models/Camps"))
    parser.add_argument("--assets", type=Path, default=Path("Game/Assets"))
    args = parser.parse_args()
    scene = local(args.assets,"Maps/Sanyin.unity").read_text()
    stamps = [verify_site(args.source,args.assets,item,scene) for item in SITES]
    for column in zip(*stamps):
        require(len(set(column)) == len(SITES), "Repeated model or receipt")
    print("OK three independent Studio assets. No network calls or points spent.")


if __name__ == "__main__":
    try:
        main()
    except (KeyError, OSError, TypeError, ValueError) as problem:
        print(f"FAILED {problem}",file=sys.stderr)
        raise SystemExit(2)
