"""Blender --background --factory-startup --python-exit-code 1 --python export-pbr.py -- ORIGINAL_DIR DERIVED_DIR

Verify the rig and PBR mesh share one UV atlas before exporting Unity data maps.
No bake, decimation, GLB rewrite or albedo replacement.
"""
from pathlib import Path
import sys, hashlib
import bpy
import numpy as np

folder, output = [Path(x).resolve() for x in sys.argv[sys.argv.index("--")+1:]]
if output == folder:
    raise ValueError("Keep the original pair separate")


def body(asset):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(folder / asset), merge_vertices=False)
    # Blender also creates an armature display icosphere for the rigged source.
    obj, = [o for o in bpy.context.scene.objects if o.type == "MESH" and o.data.uv_layers and o.data.materials]
    mesh = obj.data
    mat, = mesh.materials
    bsdf, = [n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"]
    albedo = bsdf.inputs["Base Color"].links[0].from_node.image
    digest = hashlib.sha256(albedo.packed_file.data).hexdigest()
    uv = np.empty((len(mesh.loops), 2), dtype=np.float32)
    mesh.uv_layers.active.data.foreach_get("uv", uv.ravel())
    assert len(mesh.polygons) * 3 == len(uv)
    return bsdf, digest, uv


def pixels(image):
    assert image.colorspace_settings.name == "Non-Color"
    w, h = image.size
    data = np.empty((h, w, 4), dtype=np.float32)
    image.pixels.foreach_get(data.ravel())
    return data


def export(name, data, alpha):
    path = output / name
    if path.exists():
        raise FileExistsError(path)
    h, w, _ = data.shape
    out = bpy.data.images.new(name, width=w, height=h, alpha=alpha, is_data=True)
    out.alpha_mode = "CHANNEL_PACKED" if alpha else "NONE"
    out.pixels.foreach_set(data.ravel())
    out.filepath_raw = str(path)
    out.file_format = "PNG"
    out.save()
    # A premultiplied PNG would corrupt metal where smoothness approaches zero.
    try:
        saved = bpy.data.images.load(str(path), check_existing=False)
        saved.colorspace_settings.name = "Non-Color"
        saved.alpha_mode = out.alpha_mode
        diff = pixels(saved)
        diff -= data
        delta = max(float(diff.max()), -float(diff.min()))
        if delta > 0.51 / 255:
            raise ValueError(f"{name} channel error {delta}")
        print(name, w, h, "max channel error", delta)
    except Exception:
        path.unlink(missing_ok=True)
        raise


_, old_digest, old_uv = body("Marshal_Source.glb")
bsdf, digest, uv = body("Marshal_PBR.glb")
assert digest == old_digest and np.array_equal(uv, old_uv), "Albedo or face-corner UV mismatch"
print("Matched face corners", len(uv), "albedo SHA256", digest)
normal = bsdf.inputs["Normal"].links[0].from_node
assert normal.type == "NORMAL_MAP" and normal.space == "TANGENT"
metal = bsdf.inputs["Metallic"].links[0].from_socket
rough = bsdf.inputs["Roughness"].links[0].from_socket
assert metal.node == rough.node and metal.name == "Blue" and rough.name == "Green"
rm = metal.node.inputs["Color"].links[0].from_node.image
export("Normal.png", pixels(normal.inputs["Color"].links[0].from_node.image), False)
data = pixels(rm)
data[:, :, 0] = data[:, :, 2]
data[:, :, 3] = 1 - data[:, :, 1]
data[:, :, 1:3] = 0
export("MetallicGloss.png", data, True)
