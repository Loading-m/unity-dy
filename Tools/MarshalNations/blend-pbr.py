"""Offline Blender material assembly and relocation audit. Operates on a derived copy."""
from pathlib import Path
from sys import argv
import bpy

action, path = argv[argv.index("--")+1:]
root = Path(path).resolve()
assert action in {"link", "verify"}
assert root.name.startswith("Marshal_") and root.name.endswith("_v01")
target = root / "Marshal.blend"
textures = ("Albedo.png","Normal.png","MetallicGloss.png")
for source in (target, *(root / name for name in textures)):
    assert source.is_file() and not source.is_symlink()

def contents(path):
    bpy.ops.wm.open_mainfile(filepath=str(path),load_ui=False,use_scripts=False)
    scene = bpy.context.scene
    rig, = [o for o in scene.objects if o.type=="ARMATURE"]
    mesh, = [o for o in scene.objects if o.type=="MESH" and o.data.uv_layers and o.data.materials]
    assert any(m.type=="ARMATURE" and m.object==rig for m in mesh.modifiers)
    assert 65<=len(rig.data.bones)<=75 and 0<len(mesh.data.polygons)<=22000
    material, = mesh.data.materials
    graph = material.node_tree
    shader, = [n for n in graph.nodes if n.type=="BSDF_PRINCIPLED"]
    return mesh, rig, graph, shader

def connect(folder):
    # Never rewrite the source FBX or an original Studio file.
    if (folder/"Marshal_Source.glb").exists() or (folder/"Marshal_PBR.glb").exists():
        raise ValueError("Link materials inside the isolated derived batch")
    mesh, rig, graph, shader = contents(target)
    nodes = graph.nodes
    for node in list(nodes):
        if node.type not in {"BSDF_PRINCIPLED","OUTPUT_MATERIAL"}:
            nodes.remove(node)
    for img in list(bpy.data.images):
        if not img.users and img.source=="FILE":
            bpy.data.images.remove(img)
    def make(kind, name, x, y):
        node=nodes.new(kind)
        node.name=node.label=name
        node.location=(x,y)
        return node
    def texture(filename, label, y):
        image=bpy.data.images.load(str(folder / filename),check_existing=False)
        image.colorspace_settings.name="sRGB" if filename=="Albedo.png" else "Non-Color"
        image.alpha_mode="CHANNEL_PACKED" if filename=="MetallicGloss.png" else "NONE"
        image.filepath="//"+filename
        tex=make("ShaderNodeTexImage",label,-780,y)
        tex.image=image
        tex.width=230
        return tex
    base=texture(textures[0],"甲衣底色",590)
    mask=texture(textures[2],"金属 R · 光滑 A",255)
    norm=texture(textures[1],"切线空间法线",-120)
    metal=make("ShaderNodeSeparateColor","金属度",-465,230)
    metal.mode="RGB"
    rough=make("ShaderNodeMath","粗糙度 = 1 − 光滑度",-270,105)
    rough.operation="SUBTRACT"
    rough.inputs[0].default_value=1
    normal=make("ShaderNodeNormalMap","切线空间",-422,-145)
    normal.space="TANGENT"
    normal.inputs["Strength"].default_value=.8
    link=graph.links.new
    link(base.outputs["Color"],shader.inputs["Base Color"])
    link(mask.outputs["Color"],metal.inputs["Color"])
    link(metal.outputs["Red"],shader.inputs["Metallic"])
    link(mask.outputs["Alpha"],rough.inputs[1])
    link(rough.outputs[0],shader.inputs["Roughness"])
    link(norm.outputs["Color"],normal.inputs["Color"])
    link(normal.outputs["Normal"],shader.inputs["Normal"])
    nodes.active=base
    # Imported custom shapes belong to glTF's hidden helper collection.
    # Keep them for editing, but leave the dressed mesh clear on opening.
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type!="VIEW_3D":continue
            view=area.spaces.active
            if view.shading.type=="SOLID":view.shading.color_type="TEXTURE"
            view.overlay.show_bones=False
    bpy.context.preferences.filepaths.save_version=0
    output=folder/"Marshal-material-check.blend"
    if output.exists():raise FileExistsError(output)
    bpy.ops.wm.save_as_mainfile(filepath=str(output),check_existing=False,relative_remap=False)
    verify(output)
    output.replace(target)

def verify(path):
    mesh, rig, graph, bsdf = contents(path)
    def input_from(node, key, kind, channel=None):
        edge, = node.inputs[key].links
        assert edge.from_node.type==kind
        if channel is not None:assert edge.from_socket.name==channel
        return edge.from_node
    base=input_from(bsdf,"Base Color","TEX_IMAGE","Color")
    normal=input_from(bsdf,"Normal","NORMAL_MAP","Normal")
    assert normal.space=="TANGENT"
    norm=input_from(normal,"Color","TEX_IMAGE","Color")
    metal=input_from(bsdf,"Metallic","SEPARATE_COLOR","Red")
    mask=input_from(metal,"Color","TEX_IMAGE","Color")
    rough=input_from(bsdf,"Roughness","MATH")
    assert rough.operation=="SUBTRACT" and rough.inputs[0].default_value==1
    assert input_from(rough,1,"TEX_IMAGE","Alpha")==mask
    for node, name in zip((base,norm,mask),textures):
        image=node.image
        assert image.filepath=="//"+name and not image.packed_file
        resolved=Path(bpy.path.abspath(image.filepath)).resolve()
        assert resolved==root/name and resolved.is_file() and image.source=="FILE"
        assert image.colorspace_settings.name==("sRGB" if name=="Albedo.png" else "Non-Color")
        if name=="MetallicGloss.png":assert image.alpha_mode=="CHANNEL_PACKED"
        image.reload()
        assert all(n>=1024 for n in image.size) and image.has_data and len(image.pixels)>0
    assert not bpy.data.libraries
    print("PBR OK",root.name,len(mesh.data.polygons),len(rig.data.bones),
          " ".join(f"{node.image.filepath}={node.image.size[0]}x{node.image.size[1]}" for node in (base,norm,mask)))

if action=="link":connect(root)
else:verify(target)
