#!/usr/bin/env python3
"""Offline receipt, source and Unity reference audit for the four national uniforms.

Reads local files only. Requires the same Python, Pillow and Meshopt setup as
verify-roster.py. Run the original audit separately for the first five sources.
--sources-only inspects the twelve additions and all sixteen body identities.
Default also checks the delivered FBXs, uniforms, mounted references and profiles.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import runpy
import sys

HERE = Path(__file__).resolve().parent
GLB = runpy.run_path(str(HERE / "verify-roster.py"))["GLB"]
normalize = runpy.run_path(str(HERE / "normalize-neutral.py"))["normalize"]
CLOTH = ("Qi", "Chu", "Yan", "Zhao")
TYPES = ("Blade", "Pike", "Bow", "Marshal")
FIRST = dict(Blade="Chu", Pike="Yan", Bow="Qi", Marshal="Zhao")
FACES = ("front", "left", "back", "right")


def need(condition, message):
    if not condition:
        raise ValueError(message)


def load(p):
    return json.loads(p.read_text(encoding="utf-8"))


def sha(data):
    return hashlib.sha256(data).hexdigest()


def stamp(p):
    return sha(p.read_bytes())


def guid(p):
    need(p.is_file(), f"missing asset {p}")
    return re.search(r"^guid: ([a-f0-9]{32})$", Path(str(p)+".meta").read_text(), re.M)[1]


def points_to(index, field, p):
    row = next(l for l in index.read_text().splitlines() if l.startswith("  "+field+":"))
    need(f"guid: {guid(p)}," in row, f"{field} does not reference {p.name}")


def verify_input(source, record, views, meta, unit, batch):
    steps = meta["tasks"]
    need(meta["recipe"] == batch == record["batch"], "mismatched receipt")
    need(all(job["status"] == "success" for job in steps.values()), "unfinished step")
    need(stamp(views/"concept.png") == meta["concept_sha256"], "changed concept")
    receipt = load(views/"review.json")
    need(not load(views/"preflight.json")["warnings"], "unresolved view warnings")
    need(receipt["verified_inputs"] == record["inputs"], "wrong approval")
    raw = meta.get("unregistered_views", meta["views"])
    need(set(steps["views"]["image_ids"]) == {raw[v]["image_id"] for v in FACES}, "wrong studio views")
    for name in FACES:
        need(stamp(views/(name+".png")) == receipt["png_sha256"][name], "changed preflight view "+name)
        for source_map in (raw, meta["views"]):
            original = source_map[name]
            need(original["file"] in (name+".png", name+".jpg"), "unexpected view path")
            need(stamp(views/original["file"]) == original["sha256"], "changed view "+name)
        need(record["inputs"][name] == meta["views"][name]["sha256"], "wrong approved view "+name)
    need(len(set(record["inputs"].values())) == 4, "duplicate view")
    opts = steps["generate"]["params"]
    need(opts["family"]=="smart_mesh" and opts["model_version"]=="Nexus-v2.0-20260801"
         and opts["texture"] and opts["texture_quality"]=="detailed"
         and not opts["quad"] and opts["face_limit"]==20000, "wrong Studio parameters")
    origin = "generate"
    if "texture" in steps:
        need(batch=="Marshal_Qi_v01", "unreviewed alternate texture")
        for current, previous in (("uv", "generate"), ("texture", "uv")):
            need([steps[current]["params"]["source_model_id"]] == steps[previous]["model_ids"], "UV chain mismatch")
        origin = "texture"
    for stage in (["rig", "pbr"] if unit=="Marshal" else ["rig"]):
        need([steps[stage]["params"]["source_model_id"]] == steps[origin]["model_ids"], "wrong unbound model")
    need(steps["rig"]["params"]["spec"]=="mixamo" and steps["rig"]["params"]["topology"]=="biped",
         "wrong rig")
    need([steps["export"]["params"]["source_model_id"]] == steps["rig"]["model_ids"], "rig export mismatch")
    need(record["source_sha256"] == meta["source_sha256"], "different original file")
    if unit=="Marshal":
        need(stamp(source/"Marshal_PBR.glb")==meta["pbr_sha256"], "PBR mismatch")
        need([steps["export-restored"]["params"]["source_model_id"]]==steps["pbr"]["model_ids"], "PBR source")
    expected = 120 + (5 if opts.get("pbr") else 0) + sum(
        price for op, price in (("pbr", 5), ("rig", 20), ("uv", 20), ("texture", 20)) if op in steps)
    need(expected == record["credits"], "unexpected ledger")
    return expected


def check_build(game, source, unit, nation, batch):
    siege = game/"Resources/Siege"
    art = game/"Art"
    key = nation+"_"+unit
    if unit == "Marshal":
        deployed = art/"MarshalV01" if nation == "Zhao" else art/"MarshalNations"/nation
        prefab = deployed/"MarshalSeat.prefab"
        if nation == "Zhao":
            points_to(siege/"ExternalModelCatalog.asset", "marshalPrefab", prefab)
        else:
            points_to(siege/"MarshalNations.asset", nation.lower(), prefab)
        need(guid(deployed/"Marshal.fbx") in prefab.read_text(), "wrong commander's rig")
    else:
        deployed = art/"NationalArmy"/key
        profile = (siege/"FieldArmy"/(key+".asset")).read_text()
        for field, expected in (("nation", CLOTH.index(nation)), ("role", TYPES.index(unit)),
                                ("batch", batch), ("bodyHash", stamp(source/(unit+".fbx"))),
                                ("albedoHash", stamp(source/"Albedo.png"))):
            need(f"  {field}: {expected}" in profile.splitlines(), key+" stale "+field)
        if unit == "Pike":
            rider = art/"MountedPikes"/nation/"Rider.prefab"
            points_to(siege/"MountedPikes.asset", nation.lower(), rider)
            need(guid(deployed/"Pike.fbx") in rider.read_text(), "wrong rider rig")
    for item in (unit+".fbx", "Albedo.png"):
        need(stamp(source/item)==stamp(deployed/item), "wrong deployed "+item)
    need((source/(unit+".blend")).is_file(), "missing project")


def run(root, sources_only):
    assets = root/"AssetsSource"
    book = load(assets/"Models/FourNations/receipts.json")
    rows = {x["batch"]:x for x in book["units"]}
    need(len(rows)==len(book["units"])==12, "incomplete receipts")
    slots = {}
    seen_tasks = set()
    seen_geometry = set()
    seen_albedos = set()
    total = 0
    for nation in CLOTH:
        for unit in TYPES:
            prior = FIRST[unit]==nation
            batch = unit + ("" if prior else "_"+nation) + "_v01"
            src = assets/"Models/Characters"/batch
            meta = load(src/"studio.json")
            body = (src/(unit+"_Source.glb")).read_bytes()
            need(sha(body) == meta["source_sha256"], batch+" changed original")
            if not prior:
                total += verify_input(src, rows[batch], assets/"Views"/batch, meta, unit, batch)
                for job in meta["tasks"].values():
                    for field in ("task_id", "idempotency_key"):
                        value = job[field]
                        need(value and value not in seen_tasks, batch+" repeated "+field)
                        seen_tasks.add(value)
            g = GLB(body)
            mesh, color = sha(g.positions.tobytes()), sha(g.color)
            need(mesh not in seen_geometry and color not in seen_albedos, batch+" reused body or texture")
            seen_geometry.add(mesh)
            seen_albedos.add(color)
            tris = len(g.indices)//3
            need(0 < tris <= 22000, batch+" triangle budget")
            if not prior:
                orphan = rows[batch]["neutral_orphans"]
                if orphan:
                    _, fixed, audit = normalize(body)
                    need(fixed == (src/(unit+"_Skin.glb")).read_bytes() and
                         audit == load(src/"neutral-audit.json") and orphan == audit["neutral_vertices"],
                         batch+" unexpected skin repair")
                    g = GLB(fixed)
                need(len(g.rig())==65 and all(k.startswith("mixamorig:") for k in g.rig()), batch+" rig")
                need(tris == rows[batch]["triangles"], batch+" changed topology")
            if not sources_only:
                check_build(root/"Game/Assets", src, unit, nation, batch)
            slots[nation+"_"+unit] = dict(batch=batch, triangles=tris, body=mesh, albedo=color)
    need(total == book["spent"] == book["start"]-book["end"] == 1740, "cost record mismatch")
    if not sources_only:
        need((root/"Game/Assets/Resources/Siege/FieldArmy/Roster.txt").read_text().strip()=="FourArmies-v1",
             "four-army roster not active")
    return dict(scope="source" if sources_only else "source-and-unity", units=slots, cost=total)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=HERE.parents[1])
    parser.add_argument("--sources-only", action="store_true")
    parser.add_argument("--report", type=Path)
    args = parser.parse_args()
    try:
        result = run(args.root.resolve(), args.sources_only)
        if args.report:
            args.report.parent.mkdir(exist_ok=True, parents=True)
            args.report.write_text(json.dumps(result, indent=2)+"\n")
        print("PASS", result["scope"], len(result["units"]), "distinct bodies and albedos")
    except (ValueError, KeyError, OSError, IndexError, TypeError, StopIteration) as error:
        print("FAIL", str(error), file=sys.stderr)
        sys.exit(1)
