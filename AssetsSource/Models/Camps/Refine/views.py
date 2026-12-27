"""Camera and light rigs only. Every visible surface comes from the imported Studio file."""
from math import cos,sin,tan,radians
from mathutils import Vector
import bpy
import numpy as np
from source_review import check
from geometry import vec

class CameraPass:
    def __init__(self,objects,points):
        self.scene=s=bpy.context.scene
        self.points=points
        self.middle=(points.max(axis=0)+points.min(axis=0))*.5
        self.radius=float(np.linalg.norm(points[:,:2],axis=1).max())
        self.tall=float(np.ptp(points[:,2]))
        s.render.engine="CYCLES"
        s.cycles.device="CPU"
        s.cycles.seed=31815
        s.cycles.use_denoising=True
        s.cycles.max_bounces=3
        s.cycles.diffuse_bounces=2
        s.cycles.glossy_bounces=2
        s.cycles.use_adaptive_sampling=True
        s.cycles.adaptive_threshold=.07
        s.render.resolution_percentage=100
        s.render.image_settings.file_format="PNG"
        s.render.image_settings.color_mode="RGB"
        s.render.image_settings.color_depth="8"
        s.render.film_transparent=False
        s.render.use_persistent_data=True
        s.render.dither_intensity=.55
        s.view_settings.view_transform="AgX"
        s.view_settings.look="AgX - Medium High Contrast"
        world=bpy.data.worlds.new("Studio ambient")
        s.world=world
        world.use_nodes=True
        tree=world.node_tree
        bg=next(n for n in tree.nodes if n.type=="BACKGROUND")
        bg.inputs["Color"].default_value=(.53,.61,.76,1)
        bg.inputs["Strength"].default_value=.44
        out=next(n for n in tree.nodes if n.type=="OUTPUT_WORLD")
        mix=tree.nodes.new("ShaderNodeMixShader")
        ray=tree.nodes.new("ShaderNodeLightPath")
        backdrop=tree.nodes.new("ShaderNodeBackground")
        backdrop.inputs["Color"].default_value=(.103,.127,.16,1)
        tree.links.new(ray.outputs["Is Camera Ray"],mix.inputs[0])
        tree.links.new(bg.outputs[0],mix.inputs[1])
        tree.links.new(backdrop.outputs[0],mix.inputs[2])
        tree.links.new(mix.outputs[0],out.inputs["Surface"])
        data=bpy.data.cameras.new("Tent inspection")
        data.sensor_fit="VERTICAL"
        data.sensor_height=24.
        data.clip_start=.05
        data.clip_end=200.
        self.camera=bpy.data.objects.new("Tent inspection",data)
        s.collection.objects.link(self.camera)
        s.camera=self.camera
        self.lights=[]
        for name,color,energy,size,off in [
            ("Main",(1.,.84,.69),1660.,6.,(6.,6.5,7.8)),
            ("Fill",(.69,.81,1.),725.,6.5,(-7.5,2.2,3.6)),
            ("Edge",(1.,.87,.67),1580.,4.8,(-1.5,-7.7,6.5)),
        ]:
            lamp=bpy.data.lights.new(name,"AREA")
            lamp.energy=energy
            lamp.color=color
            lamp.shape="DISK"
            lamp.size=size
            node=bpy.data.objects.new(name,lamp)
            s.collection.objects.link(node)
            self.lights.append((node,off))
        self.record=[]
        self.rotate_key(0.)

    def rotate_key(self,angle):
        a=radians(angle)
        for node,(x,y,z) in self.lights:
            node.location=Vector(self.middle)+Vector((x*cos(a)+y*sin(a),-x*sin(a)+y*cos(a),z))
            node.rotation_euler=(Vector(self.middle)-node.location).to_track_quat("-Z","Y").to_euler()

    def view(self,path,eye,aim,w,h,samples,fov=44.,ortho=None):
        cam,s=self.camera,self.scene
        cam.location=Vector(eye)
        cam.rotation_euler=(Vector(aim)-Vector(eye)).to_track_quat("-Z","Y").to_euler()
        if ortho is not None:
            cam.data.type="ORTHO"
            cam.data.ortho_scale=ortho
        else:
            cam.data.type="PERSP"
            cam.data.lens=cam.data.sensor_height/(2*tan(radians(fov)/2))
        s.cycles.samples=samples
        s.render.resolution_x=w
        s.render.resolution_y=h
        s.render.filepath=str(path)
        bpy.context.view_layer.update()
        relative=(self.points-np.asarray(eye))@np.asarray(cam.rotation_euler.to_matrix())
        if ortho:
            sy=ortho/2.
        else:
            sy=-relative[:,2]*tan(radians(fov)/2)
        u=.5+relative[:,0]/(2*sy*w/h)
        v=.5-relative[:,1]/(2*sy)
        rect=[u.min()*w,v.min()*h,u.max()*w,v.max()*h]
        self.record.append(dict(file=path.name,dimensions=[w,h],eye=vec(eye),target=vec(aim),
                          ortho=ortho,vertical_fov=fov if not ortho else None,pixel_bounds=vec(rect)))
        print("View",self.record[-1],flush=True)
        bpy.ops.render.render(write_still=True)
        check(path.is_file() and path.stat().st_size>1000, "Missing preview "+path.name)

    def compass(self,folder,angles):
        subject=np.array([0.,0.,self.middle[2]])
        for angle in angles:
            a=radians(angle)
            eye=subject+np.array([17.*sin(a),17.*cos(a),1.9])
            self.rotate_key(angle)
            self.view(folder/("From_%03d.png"%angle),eye,subject,540,540,4,ortho=max(self.radius*2.09,self.tall*1.26))

    def beauty(self,folder):
        target=self.middle
        angle,pitch=radians(28),radians(17)
        look=np.array([sin(angle)*cos(pitch),cos(angle)*cos(pitch),sin(pitch)])
        projected=(self.points-target)@np.asarray(Vector(-look).to_track_quat("-Z","Y").to_matrix())
        fov,w,h=35.,1440,1080
        slope=tan(radians(fov)/2)
        distance=max(np.max(np.abs(projected[:,0])/(slope*w/h*.895)+projected[:,2]),
                     np.max(np.abs(projected[:,1])/(slope*.825)+projected[:,2]))
        self.view(folder/"Near.png",target+distance*look,target,w,h,12,fov)
        self.view(folder/"Front.png",target+np.array([0.,14.,1.25]),target,1120,1120,8,
                  ortho=max(self.radius*2.06,self.tall*1.19))

    def broadcast(self,folder,site,station):
        # PortraitCameraRig. Standard third-field arm, zero sway, no hero camera.
        # The view is aligned on the active objective at Z=34, or the advancing
        # force near the tent. Only the tent is rendered, without pasted scenery.
        aim=np.array([site[1],1.84,station])
        raw=np.array([site[1]+2.,21.,station-13.])
        eye=aim+(raw-aim)/1.18
        def local(point):
            return np.array([site[1]-point[0],site[2]-point[2],point[1]-.6])
        self.view(folder/("Portrait_3x4.png" if station!=34 else "Court_3x4.png"),
                  local(eye),local(aim),1080,1440,8,54.)
        self.record[-1]["unity_focus"]=vec(aim)
        self.record[-1]["unity_eye"]=vec(eye)
