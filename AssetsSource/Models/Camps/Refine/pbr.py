"""Read embedded Studio textures and preserve the original glTF PBR material response."""
from pathlib import Path
import hashlib
import bpy
import numpy as np
from source_review import check, digest

def pixels(image):
    image.colorspace_settings.name="Non-Color"
    image.alpha_mode="CHANNEL_PACKED"
    w,h=image.size[:]
    check(w>0 and h>0,"Cannot decode an embedded texture")
    result=np.empty((h,w,4),dtype=np.float32)
    image.pixels.foreach_get(result.ravel())
    check(np.isfinite(result).all(),"Invalid texture samples")
    return result

def read_raw(path):
    image=bpy.data.images.load(str(path),check_existing=False)
    try:
        return pixels(image)
    finally:
        bpy.data.images.remove(image)

def convert(path,data,alpha):
    # Do not run data maps through the display transform. In particular, do
    # not premultiply metal by smoothness or invert the tangent-space green.
    h,w,_=data.shape
    out=bpy.data.images.new(path.stem+"Raw",width=w,height=h,alpha=alpha,is_data=True)
    try:
        out.alpha_mode="CHANNEL_PACKED" if alpha else "NONE"
        out.pixels.foreach_set(data.ravel())
        out.file_format="PNG"
        out.filepath_raw=str(path)
        out.save()
    finally:
        bpy.data.images.remove(out)
    check(path.is_file() and path.stat().st_size>64,"Missing texture "+path.name)
    actual=read_raw(path)
    check(actual.shape==data.shape,"Texture resized")
    actual-=data
    if not alpha:
        actual[...,3]=0
    delta=float(max(abs(actual.min()),abs(actual.max())))
    check(delta<=.511/255, f"Unexpected map conversion error {path.name} {delta}")
    return delta

def apply_color_factor(data,factor):
    for i,k in enumerate(factor[:3]):
        if k==1:continue
        channel=data[...,i]
        linear=np.where(channel<=.04045,channel/12.92,((channel+.055)/1.055)**2.4)*k
        channel[:]=np.where(linear<=.0031308,linear*12.92,1.055*linear**(1/2.4)-.055)
    data[...,3]*=factor[3]

def extract(original,folder,work,base):
    result=[]
    materials=original.gltf["materials"]
    for slot,material in enumerate(materials):
        key=base if len(materials)==1 else base+"_M%02d"%slot
        pbr=material["pbrMetallicRoughness"]
        check("baseColorTexture" in pbr, "No albedo on material "+str(slot))
        factors=pbr.get("baseColorFactor",[1.,1.,1.,1.])
        metal,rough=pbr.get("metallicFactor",1.),pbr.get("roughnessFactor",1.)
        rec={
            "key":key, "source_slot":slot, "source_name":material.get("name",""),
            "normal_scale":material.get("normalTexture",{}).get("scale",1.),
            "ao_strength":material.get("occlusionTexture",{}).get("strength",1.),
            "constant_metallic":metal if "metallicRoughnessTexture" not in pbr else None,
            "constant_smoothness":1-rough if "metallicRoughnessTexture" not in pbr else None,
            "source_base_factor":factors, "source_metal_factor":metal, "source_roughness_factor":rough,
            "alpha_mode":material.get("alphaMode","OPAQUE"), "cutoff":material.get("alphaCutoff",.5),
            "double_sided":material.get("doubleSided",False), "maps":{}
        }
        for kind,source in (("Albedo",pbr.get("baseColorTexture")),("Normal",material.get("normalTexture")),
                           ("MetallicSmoothness",pbr.get("metallicRoughnessTexture")),
                           ("AO",material.get("occlusionTexture"))):
            if source is None:continue
            image_id,blob=original.tex_bytes(source)
            ext=".png" if blob[:8]==b"\x89PNG\r\n\x1a\n" else ".jpg" if blob[:2]==b"\xff\xd8" else ".webp"
            path=work/("image_%02d"%image_id+ext)
            path.write_bytes(blob)
            data=read_raw(path)
            stats={}
            if kind=="Albedo":
                apply_color_factor(data,factors)
                stats["albedo_rgb_mean"]=[round(float(data[...,i].mean()),5) for i in range(3)]
            elif kind=="Normal":
                stats["normal_z_negative_percent"]=round(float((data[...,2]<.5).mean())*100,5)
            elif kind=="MetallicSmoothness":
                data[...,0]=metal*data[...,2]
                data[...,3]=1.-rough*data[...,1]
                data[...,1:3]=0.
                stats["metal_mean"]=round(float(data[...,0].mean()),5)
                stats["smoothness_mean"]=round(float(data[...,3].mean()),5)
            elif kind=="AO":
                data[...,1]=data[...,2]=data[...,0]
                stats["occlusion_mean"]=round(float(data[...,0].mean()),5)
            target=folder/(key+"_"+kind+".png")
            check(0<=float(data.min()) and float(data.max())<=1,"PBR values outside expected range")
            if ext==".png" and (kind=="Normal" or kind=="Albedo" and all(k==1. for k in factors)):
                target.write_bytes(blob)
                delta=0
            else:
                delta=convert(target,data,kind in ("MetallicSmoothness","Albedo"))
            rec["maps"][kind]=dict(file=target.name,source_image=image_id,
                    source_sha256=hashlib.sha256(blob).hexdigest(),sha256=digest(target),
                    size=[data.shape[1],data.shape[0]], srgb=kind=="Albedo",
                    max_channel_error=round(delta,7),**stats)
            del data
        result.append(rec)
    return result
