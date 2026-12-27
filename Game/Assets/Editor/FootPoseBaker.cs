using System;
using System.Collections.Generic;
using UnityEngine;
using Fenghuo.Game.Battle;
using static UnityEngine.Mathf;

// Editor-only sampler. Pass an instantiated, unparented FBX, not the asset.
// World +Z is forward, +Y up. Skin with bone.localToWorldMatrix * bindpose.
// Every sample starts from the bind pose and can be requested out of order.
public sealed partial class FootPoseBaker
{
    public struct Pose
    {
        // New weapons use the grip as origin and point down local +Z.
        // The Court matrices instead transform the old pre-positioned vertices.
        public Matrix4x4 weapon,shield,courtWeapon,courtShield;
        public Matrix4x4 bow,arrow,quiver,stringTop,stringBottom;
        public Vector3 leftGrip,rightGrip,edgeBase,edgeTip,nock;
        public float draw,gripError;
        public bool arrowVisible;
    }

    readonly int role;
    readonly Transform hips,spine,chest,head;
    readonly Transform[] joints;
    readonly Quaternion[] bind;
    readonly Dictionary<string,Transform> bones=new();
    readonly Side left,right;
    readonly float ankleY,standY,toeLength,heelLength;
    // Sole silhouettes from the actual FBX. A long metal sabaton needs
    // more clearance at toe-off than an archer's leather boot does.
    readonly List<Vector3> leftBoot=new(),rightBoot=new();
    static readonly Vector3 BladeHand=new(.29f,1.032f,.388f), PikeHand=new(.3072f,.96f,.315816f);
    static readonly Vector3 ShieldHand=new(-.285f,1.025f,.405f);

    static string Key(string name){
        int start=name.LastIndexOf(':')+1;
        string key=name.Substring(start).Replace("_","").Replace(" ","").ToLowerInvariant();
        return key.StartsWith("mixamorig",StringComparison.Ordinal)
            ? key.Substring(9).TrimStart('0','1','2','3','4','5','6','7','8','9') : key;
    }
    Transform Find(string name)=>bones.TryGetValue(Key(name),out var bone)?bone:null;
    internal Transform Need(string name)=>Find(name)??throw new InvalidOperationException("FootPoseBaker missing "+name);
    static float Dist(Transform a,Transform b)=>(a.position-b.position).magnitude;
    static float S(float t,float lo,float hi)=>SmoothStep(0,1,InverseLerp(lo,hi,t));
    static Matrix4x4 Place(Vector3 point,Quaternion rotation)=>Matrix4x4.TRS(point,rotation,Vector3.one);
    static Quaternion Frame(Vector3 axis,Vector3 palm){
        Vector3 up=Vector3.ProjectOnPlane(palm,axis);
        if(up.sqrMagnitude<.00001f)up=Vector3.ProjectOnPlane(Vector3.right,axis);
        return Quaternion.LookRotation(axis,up);
    }

    // Two fixed lengths. The pole selects an elbow/knee plane without relying
    // on FBX bone roll, local axis conventions or the preceding frame.
    sealed class Chain
    {
        public readonly Transform top,mid,end;
        public readonly float reach;
        readonly float a;
        public readonly float b;
        readonly Quaternion rest;
        public Chain(Transform top,Transform mid,Transform end){
            this.top=top;this.mid=mid;this.end=end;
            a=Dist(top,mid);b=Dist(mid,end);reach=a+b-.0025f;
            rest=end.rotation;
            if(!mid.IsChildOf(top)||!end.IsChildOf(mid)||Min(a,b)<.055f||Max(a,b)>.72f)
                throw new InvalidOperationException($"Invalid chain {top.name}: {a:F3}/{b:F3}");
        }
        // Neutral hand direction for a two-bone arm with its palm held straight.
        public Vector3 ReachPalm(Vector3 hold,Vector3 pole,float palm){
            var ray=hold-top.position;
            float fore=b+palm;
            float d=Clamp(ray.magnitude,Abs(a-fore)+.008f,a+fore-.0025f);
            Vector3 axis=ray.normalized;
            Vector3 bend=Vector3.ProjectOnPlane(pole,axis);
            if(bend.sqrMagnitude<.00001f)bend=Vector3.ProjectOnPlane(Vector3.right,axis);
            float along=(a*a-fore*fore+d*d)/(2*d);
            return (axis*(d-along)-bend.normalized*Sqrt(Max(0,a*a-along*along))).normalized;
        }
        public void Solve(Vector3 goal,Vector3 pole,Quaternion delta){
            var ray=goal-top.position;
            float d=Clamp(ray.magnitude,Abs(a-b)+.008f,reach);
            Vector3 axis=ray.sqrMagnitude>.00001f?ray.normalized:Vector3.forward;
            Vector3 bend=Vector3.ProjectOnPlane(pole,axis);
            if(bend.sqrMagnitude<.00001f)bend=Vector3.ProjectOnPlane(Vector3.right,axis);
            float u=(a*a-b*b+d*d)/(2*d);
            var upper=axis*u+bend.normalized*Sqrt(Max(0,a*a-u*u));
            top.rotation=Quaternion.FromToRotation(mid.position-top.position,upper)*top.rotation;
            mid.rotation=Quaternion.FromToRotation(end.position-mid.position,axis*d-upper)*mid.rotation;
            end.rotation=delta*rest;
        }
    }

    sealed class Side
    {
        public readonly Chain arm,leg;
        public readonly Transform clavicle;
        public readonly float sign;
        readonly Transform socket;
        readonly Vector3 palm,localPalm,shoulder;
        readonly int profession;
        readonly Quaternion unbind;
        public Side(FootPoseBaker rig,string side,float sign){
            this.sign=sign;profession=rig.role;
            Transform B(string tail)=>rig.Need(side+tail);
            clavicle=rig.Find(side+"Shoulder");
            if(clavicle)shoulder=clavicle.localPosition;
            arm=new Chain(B("Arm"),B("ForeArm"),B("Hand"));
            leg=new Chain(B("UpLeg"),B("Leg"),B("Foot"));
            socket=rig.Find(sign<0?"socket_hand_L":"socket_hand_R");
            var hand=arm.end;
            var index=rig.Find(side+"HandIndex1");var pinky=rig.Find(side+"HandPinky1");
            var curl=rig.Find(side+"HandMiddle3");var tip=rig.Find(side+"HandMiddle4");
            var offset=socket?socket.position-hand.position:Vector3.zero;
            Vector3 along=Vector3.forward;
            if(index&&pinky){
                along=index.position-pinky.position;
                var knuckles=.5f*(index.position+pinky.position);
                if(curl&&tip&&Dist(curl,tip)<.066f&&(knuckles-tip.position).magnitude<.112f){
                    // Some auto-generated sockets sit in the wrist guard.
                    var centre=.5f*knuckles+.32f*tip.position+.18f*curl.position-hand.position;
                    if((centre-offset).magnitude>.032f)offset=centre;
                }else if(offset.magnitude<.048f)offset=knuckles-hand.position;
            }
            if(offset.magnitude<.036f||offset.magnitude>.175f)
                offset=(hand.position-arm.mid.position).normalized*.088f;
            palm=offset;
            localPalm=hand.InverseTransformVector(palm);
            if(socket&&socket.IsChildOf(hand))socket.position=hand.position+palm;
            var forward=Vector3.ProjectOnPlane(along,palm);
            if(forward.sqrMagnitude<.000001f)forward=Vector3.ProjectOnPlane(Vector3.forward,palm);
            unbind=Quaternion.Inverse(Quaternion.LookRotation(forward,palm));
        }
        public Vector3 Centre(Quaternion frame)=>arm.top.position+frame*unbind*palm;
        public Vector3 Limit(Vector3 grip,Quaternion frame){
            var c=Centre(frame);
            return c+Vector3.ClampMagnitude(grip-c,arm.reach);
        }
        public void RestoreShoulder(){if(clavicle)clavicle.localPosition=shoulder;}
        // Some heavy coats have shorter arms. Let the scapula protract for
        // the push rather than moving the crossbar or stretching either bone.
        public void ReachGate(Vector3 handle,Quaternion frame){
            if(!clavicle)return;
            var extra=handle-Limit(handle,frame);
            if(extra.sqrMagnitude>1e-8f)clavicle.position+=Vector3.ClampMagnitude(extra,.055f);
        }
        Quaternion support;
        public float SupportHeight(){
            // Evaluate under the real, already rolled hierarchy. Reconstructing
            // the rotation in world space can cross a half-float rounding edge.
            var current=arm.top.localRotation;
            arm.top.localRotation=support;
            float value=arm.mid.position.y;
            arm.top.localRotation=current;
            return Min(value,arm.mid.position.y);
        }
        public Vector3 Grip(Quaternion frame,Vector3 target,Vector3 pole,bool staff=false,float down=0){
            // First solve the original contact, including reach limits and any
            // authored slide along the shaft. Neither weapon nor hand anchor
            // can move during the subsequent wrist correction.
            var originalTop=arm.top.localRotation;
            var originalElbow=arm.mid.localRotation;
            void Restore(){arm.top.localRotation=originalTop;arm.mid.localRotation=originalElbow;}
            var delta=frame*unbind;
            arm.Solve(target-delta*palm,pole,delta);
            Vector3 Contact()=>socket&&socket.IsChildOf(arm.end)?socket.position:arm.end.TransformPoint(localPalm);
            var hold=Contact();
            support=arm.top.localRotation;
            // Keep the metacarpals in line with the elbow. Guide the roll of
            // the fist around the handle, particularly when blade and forearm
            // are nearly parallel at the end of a thrust. The rear pike elbow
            // needs clearance behind the torso in the gather.
            var shaft=frame*Vector3.forward;
            float length=palm.magnitude;
            bool blade=!staff&&profession==0&&sign>0;
            bool spear=!staff&&profession==1&&sign>0;
            var aim=spear?new Vector3(1.2f,-.24f,-1.15f):pole;
            // Once the weapon slips out, let both elbows open away from the
            // paving instead of levering up the back and moving the planted feet.
            if(down>0){
                var open=profession==1?new Vector3(3*sign,-1,1):profession==2?
                    new Vector3(.2f*sign,-1,.45f):new Vector3(0,-1,-.10f);
                aim=Vector3.Lerp(aim,open,S(down,.05f,.95f));
            }
            var neutral=arm.ReachPalm(hold,aim,length);
            float axial=Vector3.Dot(neutral,shaft);
            var guide=frame*Vector3.up*(spear?-1:1);
            var radial=neutral-axial*shaft;
            if(blade)guide=Vector3.ProjectOnPlane(new Vector3(-1,-.4f,-.38f).normalized,shaft);
            float bias=blade?.60f:staff?.33f:profession==1?.23f:.28f;
            var planar=(radial+guide*bias).normalized;
            if(planar.sqrMagnitude<.5f)planar=frame*Vector3.up;
            float tilt=axial*.49f;
            var up=planar*Sqrt(1-tilt*tilt)+shaft*tilt;
            var ray=hold-arm.top.position;
            float d=ray.magnitude;
            // Respect the original two-bone maximum length even at full reach.
            float cone=Clamp((d*d+length*length-arm.reach*arm.reach)/Max(.00001f,2*length*d),-1,1);
            if(Vector3.Dot(up,ray.normalized)<cone){
                var tangent=Vector3.ProjectOnPlane(up,ray).normalized;
                if(tangent.sqrMagnitude<.5f)return hold;
                up=ray.normalized*cone+tangent*Sqrt(1-cone*cone);
            }
            var axis=Vector3.ProjectOnPlane(shaft,up);
            if(axis.sqrMagnitude>.0001f){
                var adjusted=Quaternion.LookRotation(axis,up)*unbind;
                var next=ray-(arm.b+length)*up;
                Restore();
                arm.Solve(hold-adjusted*palm,next,adjusted);
                if((Contact()-hold).sqrMagnitude>1e-8f){Restore();arm.Solve(target-delta*palm,pole,delta);}
            }
            return hold;
        }
    }

    public FootPoseBaker(GameObject model,int role){
        if(!model||role<0||role>2)throw new ArgumentException("FootPoseBaker expects a biped and role 0..2");
        this.role=role;
        joints=model.GetComponentsInChildren<Transform>(true);
        foreach(var t in joints)bones[Key(t.name)]=t;
        hips=Need("Hips");spine=Need("Spine");head=Need("Head");
        chest=Find("Spine2")??Find("Spine1")??spine;
        var lf=Need("LeftFoot");var rf=Need("RightFoot");
        var across=(Need("RightArm").position-Need("LeftArm").position).normalized;
        var up=Vector3.ProjectOnPlane(head.position-.5f*(lf.position+rf.position),across).normalized;
        float Leg(string s)=>Dist(Need(s+"UpLeg"),Need(s+"Leg"))+Dist(Need(s+"Leg"),Need(s+"Foot"));
        float span=.5f*(Leg("Left")+Leg("Right"));
        if(span<.00001f||up.sqrMagnitude<.5f)throw new InvalidOperationException("Invalid FBX bind pose");
        var root=model.transform;
        root.rotation=Quaternion.Inverse(Quaternion.LookRotation(Vector3.Cross(across,up),up))*root.rotation;
        root.localScale*=.812f/span;
        root.position-=hips.position;
        var toe=Find("RightToeBase");
        if(toe&&toe.position.z<=rf.position.z)throw new InvalidOperationException("Mirrored FBX or swapped left/right bones");
        left=new Side(this,"Left",-1);right=new Side(this,"Right",1);
        chestBind=chest.rotation;
        float floor=float.PositiveInfinity;
        foreach(var skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true)){
            if(!skin.sharedMesh||!skin.sharedMesh.isReadable)continue;
            var m=skin.localToWorldMatrix;
            foreach(var vertex in skin.sharedMesh.vertices){
                Vector3 v=m.MultiplyPoint3x4(vertex);
                floor=Min(floor,v.y);
                bool l=v.x<0;
                var d=v-(l?lf:rf).position;
                if(d.y<.021f&&Abs(d.x)<.152f&&Abs(d.z)<.337f)
                    (l?leftBoot:rightBoot).Add(d);
            }
        }
        float height=.5f*(lf.position.y+rf.position.y)-floor;
        ankleY=height>.055f&&height<.19f?height:.119f;
        toeLength=toe?Clamp(Vector3.ProjectOnPlane(toe.position-rf.position,Vector3.up).magnitude+.038f,.143f,.209f):.172f;
        heelLength=Clamp(ankleY*.62f,.059f,.079f);
        standY=ankleY+.737f-.5f*(left.leg.top.position.y+right.leg.top.position.y);
        bind=new Quaternion[joints.Length];
        for(int i=0;i<joints.Length;i++)bind[i]=joints[i].localRotation;
    }

    void Step(Side side,float plant,float coil,float buckle,float down){
        float s=side.sign;
        bool front=s<0;
        float x=.182f+.078f*plant+.052f*buckle+.118f*down;
        float z=front?.123f+.243f*plant:-.126f-.067f*plant;
        float y=ankleY+(front?.053f*4*plant*(1-plant):0);
        z+=s*.12f*down;
        var foot=new Vector3(x*s,y,z);
        var pole=new Vector3(s*(.22f+.52f*buckle+.41f*down),.025f,1);
        side.leg.Solve(foot,pole,Quaternion.Euler(s*9*down,s*(9+5*coil+27*down),s*12*down));
    }

    // One shared phase convention: left heel contact at zero, right at .5.
    // At the instant of lift-off and touch-down, the flight spline has the
    // same world-space velocity as the supporting foot. Roll the actual shoe
    // about its heel or ball instead of pivoting through the paving.
    void Stride(Side side,float u,int clip){
        float sign=side.sign;
        float t=Repeat(u+(sign<0?0:.5f),1);
        bool run=clip==1,back=clip==InfantryGait.RetreatClip;
        float lateral=clip==InfantryGait.LeftClip?-1:clip==InfantryGait.RightClip?1:0;
        bool flank=lateral!=0;
        float stance=run?.302f:flank?.559f:back?.607f:.596f;
        float stride=run?InfantryGait.Run:flank?InfantryGait.Side:back?InfantryGait.Retreat:InfantryGait.Walk;
        float swing=Clamp01((t-stance)/(1-stance));
        float arc=Sin(PI*swing);
        float rise=arc*arc*(1+.32f*Sin(2*PI*swing));
        float along=(stance*.5f-t+SmoothStep(0,1,swing))*stride;
        if(run){
            // Scoop the heel up before swinging the shin, then pull the boot
            // back under the hip before landing. Avoid an IK knee lock.
            along+=.042f*S(swing,0,.135f)*(1-S(swing,.145f,.36f));
            along-=.069f*S(swing,.65f,.835f)*(1-S(swing,.855f,1));
        }
        float pitch=run?-5+5*S(t,0,.081f)+45*S(t,.177f,.502f)-50*S(t,.52f,.907f):
            flank?8*rise:back?11-11*S(t,0,.159f)-7*S(t,.39f,.609f)+18*S(t,.61f,.933f):
            -10+10*S(t,0,.107f)+30*S(t,.387f,.666f)-40*S(t,.666f,.934f);
        float pivot=pitch>0?toeLength:-heelLength;
        float rad=pitch*Deg2Rad;
        float roll=Sin(rad)*ankleY+(1-Cos(rad))*pivot;
        float support=0;
        var sole=sign<0?leftBoot:rightBoot;
        float co=Cos(rad),si=Sin(rad);
        foreach(var d in sole)support=Max(support,-co*d.y+si*d.z);
        if(support<.047f)support=ankleY*co+si*pivot;
        float y=support+.001f+rise*(run?.188f:flank?.089f:back?.093f:.084f);
        float z=flank?-sign*.097f:along*(back?-1:1);
        float x=sign*(flank?.239f:back?.146f:run?.101f:.118f)+lateral*along;
        x+=sign*rise*(flank?.031f:.017f);
        float toeAngle=sign*(flank?11:back?9:run?4:6);
        var pole=new Vector3(sign*(flank?.25f:.145f)+lateral*.16f,.02f,1);
        var goal=new Vector3(x+roll*Sin(toeAngle*Deg2Rad),y,z+roll*Cos(toeAngle*Deg2Rad));
        side.leg.Solve(goal,pole,Quaternion.Euler(pitch,toeAngle,0));
    }

    Pose Travel(float u,int clip){
        bool run=clip==1,back=clip==InfantryGait.RetreatClip,flank=clip>=InfantryGait.LeftClip;
        float phase=2*PI*u;
        float fore=back?-.73f:flank?.36f:1;
        float flankSign=clip==InfantryGait.LeftClip?-1:clip==InfantryGait.RightClip?1:0;
        float beat=Cos(phase)*fore;
        float contact=Sin(phase-.15f);
        float counter=Cos(phase-.36f)*fore;
        float rise=run?-.021f-.041f*Cos(phase*2-1.54f):flank?-.071f-.019f*Cos(phase*2-1.1f):
            back?-.032f-.022f*Cos(phase*2-.93f):.009f-.026f*Cos(phase*2-.82f);
        float weight=(run?.021f:flank?.044f:.037f)*contact;
        float hipsYaw=(run?10.9f:8.1f)*beat;
        float turn=(run?11:8)*counter;
        float yaw=role==2?15:role==1?13:-5;
        float lean=(run?13.2f:back?4.4f:flank?8.3f:5.8f)+Sin(2*phase-.39f)*(run?2.1f:1.15f);
        float bank=-(run?2.23f:3.45f)*contact-6*flankSign;
        hips.position=new Vector3(-weight,standY+rise,run?.024f:flank?0:.007f);
        void Set(Transform bone,float pitch,float degrees,float tilt)=>
            bone.rotation=Quaternion.Euler(pitch,degrees,tilt)*bone.rotation;
        // Hip and ribcage counter-rotate. The arms lag the ribs and the
        // head follows less of the horizontal sway than the shoulders.
        Set(hips,lean*.17f,hipsYaw+yaw*.17f,bank*.68f);
        Set(spine,lean*.57f,-.65f*hipsYaw-turn*.65f+yaw*.42f,-bank*.66f);
        Set(chest,lean*.26f,-.35f*hipsYaw-turn*.35f+yaw*.41f,-bank*.76f);
        Set(head,-lean*.74f+1.45f*Sin(phase*2-.71f),-yaw*.89f+.79f*turn,bank*.56f);
        if(left.clavicle)Set(left.clavicle,0,(role==0?11:21)-4*counter,-2*contact);
        if(right.clavicle)Set(right.clavicle,0,-13-4*counter,2*contact);
        Stride(left,u,clip);
        Stride(right,u,clip);
        float sway=Cos(phase-.53f)*fore;
        float handY=.69f*rise-.018f*Sin(phase*2-.57f);
        var shift=new Vector3(-.58f*weight+.019f*sway,handY,(role==0?.14f:.077f)*sway);
        if(role!=2){
            shift.z-=run?.038f:.055f;
            var angle=Quaternion.Euler(3.6f*Sin(2*phase-.44f)-3*sway,-4.2f*sway+2*flankSign,3*contact);
            return Melee(0,0,shift,(run?.76f:.61f)*sway,0,angle,carry:sway);
        }
        // A travelling archer carries a relaxed bow at the side. The free
        // hand swings rather than pulling the nock with every footfall.
        var tilt=Quaternion.Euler((run?46:36)+5.1f*sway,-15-8*sway,-10+3*contact);
        var lf=Frame(tilt*Vector3.up,tilt*Vector3.forward);
        var rf=Frame(Vector3.up,new Vector3(-.72f,0,1));
        var l=left.Grip(lf,new Vector3(-.34f-weight,1.02f+handY-.034f*sway,.33f-.116f*sway),
            new Vector3(-.94f,-1,-.33f));
        var r=right.Grip(rf,new Vector3(.31f-weight,1.018f+handY+.061f*sway,.17f+.196f*sway),
            new Vector3(.83f,-1,-.55f));
        var backFrame=chest.rotation*Quaternion.Inverse(chestBind);
        var pose=new Pose{leftGrip=l,rightGrip=r,bow=Place(l,tilt),arrow=Place(l,tilt),
            nock=l+tilt*new Vector3(.012f,.02f,-.185f),
            quiver=Place(chest.position+backFrame*new Vector3(-.15f,-.406f,-.216f),
                backFrame*Quaternion.FromToRotation(Vector3.up,new Vector3(.36f,.51f,-.01f)))};
        Strings(ref pose);
        return pose;
    }

    // SiegeGate moves the rank and the log together. Keep both hands on the
    // transverse handle even while the feet stride and the shoulders rock.
    Pose Gate(bool brace,float u){
        float phase=u*2*PI;
        float step=Sin(phase);
        float shock=brace?S(u,.015f,.185f)*(1-S(u,.185f,.53f)):0;
        float push=brace?S(u,.25f,.59f)*(1-S(u,.59f,.995f)):0;
        float bob=brace?.012f*step:-.026f*Cos(phase*2);
        float lean=brace?7-9*shock+6*push:8+2*step;
        hips.position=new Vector3(.023f*step,standY-.031f+bob-.052f*shock,
            .028f-.061f*shock+.037f*push);
        hips.rotation=Quaternion.Euler(lean*.22f,-5*step,0)*hips.rotation;
        spine.rotation=Quaternion.Euler(lean*.78f,6*step,1.2f*step)*spine.rotation;
        head.rotation=Quaternion.Euler(-lean*.56f+7*shock,0,-1.2f*step)*head.rotation;
        Vector3 Hand(Side side){
            float s=side.sign;
            if(side.clavicle)side.clavicle.rotation=Quaternion.Euler(0,-s*(20+5*push),0)*side.clavicle.rotation;
            float stride=brace?-s*.18f-(s>0?.127f*shock:0):s*step*.235f;
            float lift=brace?(s>0?.046f*4*shock*(1-shock):0):.104f*Max(0,s*Cos(phase));
            side.leg.Solve(new Vector3(.188f*s,ankleY+lift,stride),new Vector3(.27f*s,0,1),
                Quaternion.Euler(26*lift,9*s,0));
            var goal=brace?new Vector3(.27f*s,1.34f,.535f):new Vector3(.22f*s,1.187f,.54f);
            var frame=Frame(brace?Vector3.up:Vector3.right*s,new Vector3(0,brace?.08f:.31f,1));
            side.ReachGate(goal,frame);
            return side.Grip(frame,goal,new Vector3(.62f*s,-1,-.12f),true);
        }
        var l=Hand(left);var r=Hand(right);
        float y=brace?1.34f:1.187f,z=brace?.535f:.54f,x=brace?.27f:.22f;
        return new Pose{ leftGrip=l,rightGrip=r,
            gripError=Max((l-new Vector3(-x,y,z)).magnitude,(r-new Vector3(x,y,z)).magnitude) };
    }

    // A hit travels through the upper chest before weight is caught on the
    // displaced foot. Keep the support shoe planted and solve the hands again
    // after moving the shoulders, including both hands of a spear carrier.
    Pose Recoil(int direction,float u){
        // Direction is local impulse, not the direction the attacker is facing.
        float x=direction==2?-1:direction==3?1:0;
        float z=direction==0?-1:direction==1?1:0;
        float catchFoot=x!=0?x:-z;
        float chestKick=S(u,0,.17f)*(1-S(u,.23f,.70f));
        float headLag=S(u,.04f,.255f)*(1-S(u,.255f,.65f));
        float shift=S(u,.035f,.395f)*(1-S(u,.47f,.97f));
        float give=S(u,.155f,.5f)*(1-S(u,.5f,.955f));
        float catchUp=S(u,.39f,.635f)*(1-S(u,.635f,1));
        float load=S(u,.05f,.395f);
        float back=S(u,.565f,.965f);
        float step=load-back;
        float lift=Sin(PI*load)*.094f+Sin(PI*back)*.064f;
        float torque=catchFoot*(14*chestKick+7*shift-6*catchUp);
        float baseYaw=role==2?29:role==1?17:-6;
        float pitch=z*(24*chestKick-9*catchUp)+7*give;
        float roll=-x*(21*chestKick-7*catchUp)-catchFoot*4*shift;
        float sink=.081f*give+.024f*shift;
        hips.position=new Vector3(x*.106f*shift+.022f*catchFoot*shift,standY-sink,z*.124f*shift);
        void Bend(Transform bone,float a,float b,float c)=>
            bone.rotation=Quaternion.Euler(a,b,c)*bone.rotation;
        Bend(hips,.72f+pitch*.16f,baseYaw*.19f+torque*.17f,roll*.23f);
        Bend(spine,2.12f+pitch*.46f,baseYaw*.41f+torque*.46f,roll*.4f);
        Bend(chest,1.16f+pitch*.38f,baseYaw*.40f+torque*.37f,roll*.37f);
        Bend(head,-2.36f-pitch*.58f+z*headLag*12+5*give,-baseYaw*.84f-torque*.32f,-roll*.35f-4*x*headLag);
        if(left.clavicle)Bend(left.clavicle,0,(role==0?12:24)-7*chestKick,-7*headLag);
        if(right.clavicle)Bend(right.clavicle,0,-14+11*chestKick,6*headLag);
        void Catch(Side side){
            float sign=side.sign;
            bool moves=catchFoot==sign;
            float advance=moves?step:0;
            float height=moves?lift:0;
            var foot=new Vector3(.182f*sign+advance*(.047f*sign+.174f*x),
                ankleY+height,(sign<0?.123f:-.126f)+.214f*z*advance);
            side.leg.Solve(foot,new Vector3(sign*(.22f+.38f*give),.025f,1),
                Quaternion.Euler(-z*height*101,sign*(9+10*advance),0));
        }
        Catch(left);Catch(right);
        var hands=new Vector3(x*(.112f*shift+.116f*chestKick)+catchFoot*.044f*headLag,
            .055f*chestKick-sink-.071f*give,z*(.10f*shift+.131f*chestKick)-.041f*give);
        var tip=Quaternion.Euler(-13*chestKick+11*give,torque*.72f,roll*.9f+catchFoot*8*headLag);
        return role==2?Bow(u,0,0,hands,false,false,false,0,tip):Melee(0,0,hands,0,0,tip);
    }

    // 0..5 Idle, Run, Attack, Death, CarryRam, BraceGate. 6..9 are one-shot hits, 10 raises the shield.
    // Preserve every old clip index, including gate bearers and the bow.
    public Pose Sample(int clip,float u,int form=0){
        if(form<0||form>CombatMotion.ExtraForms(role)||form!=0&&clip!=2)
            throw new ArgumentOutOfRangeException(nameof(form));
        if(clip<0||clip>InfantryGait.RightClip||(clip==10&&role!=0)||float.IsNaN(u))throw new ArgumentOutOfRangeException();
        u=Clamp01(u);
        left.RestoreShoulder();right.RestoreShoulder();
        for(int i=0;i<joints.Length;i++)joints[i].localRotation=bind[i];
        if(clip==1||clip>=InfantryGait.WalkClip)return Travel(u,clip);
        if(clip>=6&&clip<10)return u==0||u==1?Sample(0,0):Recoil(clip-6,u);
        if(clip==4||clip==5)return Gate(clip==5,u);
        float brace=clip==10?u:0;
        bool attack=clip==2,dead=clip==3;
        float phase=u*2*PI;
        float breath=clip==0?Sin(phase):0;
        float recoil=0;
        float strike=attack&&role!=2?CombatMotion.StrikePose(role,u,out recoil):0;
        float drive=Max(0,strike),coil=Max(0,-strike),chamber=Max(0,-recoil);
        float ret=Max(0,recoil);
        float aim=role==2&&attack?S(u,0,.33f)*(1-S(u,.69f,.995f)):0;
        float draw=role==2&&attack?S(u,.075f,.57f)*(1-S(u,.67f,.725f)):0;
        float plant=attack?S(u,.119f,.446f)*(1-S(u,.61f,.982f))*(role==2?.31f:1):0;
        float shock=dead?S(u,0,.125f)*(1-S(u,.14f,.36f)):0;
        float down=dead?S(u,.205f,.775f):0;
        float buckle=dead?S(u,.06f,.385f)*(1-S(u,.435f,.83f)):0;
        float yaw=role==2?29+23*aim:role==1?17+14*drive-8*chamber:-6-24*strike+13*ret;
        yaw+=8*shock+17*brace;
        float lean=4+8*drive-8*coil-13*shock+26*buckle+breath;
        hips.position=new Vector3(-.034f*plant+.071f*buckle,
            standY+.008f*breath-.073f*plant-.066f*coil-.29f*buckle,
            .115f*plant-.076f*coil-.064f*chamber-.032f*shock);
        if(form>0){
            float load=S(u,.015f,.25f)*(1-S(u,.265f,.531f));
            float reach=S(u,.254f,.528f)*(1-S(u,.591f,.975f));
            float recover=S(u,.526f,.684f)*(1-S(u,.687f,.997f));
            bool sweep=form==3,shortPoint=form==2;
            if(role==1){
                yaw=17-14*load+(form==1?22:14)*reach+7*recover;
                lean=4-3*load+(form==1?11:4)*reach+3*recover;
                hips.position+=new Vector3(-.026f,form==1?-.06f:.026f,-.032f)*reach;
            }else{
                yaw=-6+(sweep?34:shortPoint?15:23)*load-
                    (sweep?46:shortPoint?17:29)*reach-(sweep?11:-14)*recover;
                lean=4+(shortPoint?2:-5)*load+(shortPoint?6:sweep?2:14)*reach+2*recover;
                hips.position+=new Vector3(-.017f,sweep?.041f:shortPoint?-.018f:-.034f,shortPoint?-.067f:.034f)*reach;
            }
        }
        if(brace>0){
            lean+=6.5f*brace;
            hips.position+=new Vector3(-.044f,-.071f,.046f)*brace;
        }
        void Twist(Transform part,float pitch,float turn,float roll)=>
            part.rotation=Quaternion.Euler(pitch,turn,roll)*part.rotation;
        Twist(hips,lean*.18f,yaw*.19f,0);
        Twist(spine,lean*.53f,yaw*.41f,-4*drive+4*coil+6*buckle);
        Twist(chest,lean*.29f,yaw*.40f,-4*shock);
        Twist(head,-lean*.59f+11*buckle+9*down,-yaw*.84f,12*down);
        if(left.clavicle)Twist(left.clavicle,0,role==0?12+16*brace:24+8*aim,0);
        if(right.clavicle)Twist(right.clavicle,0,-14-17*drive+12*aim,0);
        Step(left,plant,coil,buckle,down);
        Step(right,plant,coil,buckle,down);
        var shift=new Vector3(0,.011f*breath-.13f*buckle,0);
        var pose=role==2?Bow(u,draw,aim,shift,attack,false,dead,down):Melee(strike,recoil,shift,0,down,brace:brace,form:form,u:u);
        if(dead)Fall(ref pose,u,down);
        return pose;
    }

    Pose Melee(float strike,float recovery,Vector3 shift,float stride,float down,Quaternion? impulse=null,float brace=0,float carry=0,int form=0,float u=0){
        bool cut=role==0;
        var hand=cut?BladeHand:PikeHand;
        var bindBase=CombatMotion.Weapon(role,false,0);
        var bindTip=CombatMotion.Weapon(role,true,0);
        var edge=CombatMotion.Weapon(role,false,strike,recovery);
        var tip=CombatMotion.Weapon(role,true,strike,recovery);
        // Preserve the gameplay arc, including its independent return channel.
        var motion=Quaternion.Euler(-7*stride,6*stride,0)
            *Quaternion.FromToRotation(bindTip-bindBase,tip-edge);
        var grip=edge+motion*(hand-bindBase)+shift;
        if(form>0){
            // The grip and blade follow separate curves. The hand first moves
            // back, then the point levels, then hips and elbow drive it forward.
            // The wrist lifts or folds along another path before returning.
            Vector3 cock,thrust,past,wind,aim,exit;
            if(!cut){
                bool low=form==1;
                cock=new Vector3(.34f,low?.868f:1.077f,low?-.201f:-.316f);
                thrust=new Vector3(.18f,low?.8f:1.11f,low?.368f:.196f);
                past=new Vector3(.287f,low?.904f:1.08f,.167f);
                wind=new Vector3(.22f,low?.012f:.241f,1);
                aim=new Vector3(-.144f,low?-.119f:.142f,1);
                exit=new Vector3(-.26f,low?.035f:.162f,1);
            }else if(form==1){
                cock=new Vector3(.462f,.92f,-.128f);
                thrust=new Vector3(.095f,1.087f,.688f);
                past=new Vector3(.257f,.98f,.396f);
                wind=new Vector3(.255f,.28f,1);
                aim=new Vector3(-.136f,.099f,1);
                exit=new Vector3(-.296f,.397f,1);
            }else if(form==2){
                // Tight inside jab from under the shield rim.
                cock=new Vector3(.43f,.84f,-.14f);
                thrust=new Vector3(.102f,.898f,.38f);
                past=new Vector3(.315f,.835f,.205f);
                wind=new Vector3(.63f,-.115f,1);
                aim=new Vector3(-.25f,.385f,1);
                exit=new Vector3(.076f,.637f,1);
            }else{
                // A sweeping high cut carries the point across the shoulder
                // line, then turns its flat out while the torso unwinds.
                cock=new Vector3(.672f,1.304f,.057f);
                thrust=new Vector3(-.168f,1.352f,.49f);
                past=new Vector3(-.196f,1.095f,.436f);
                wind=new Vector3(1,.137f,.158f);
                aim=new Vector3(-1,-.063f,.536f);
                exit=new Vector3(-.64f,-.57f,.718f);
            }
            var rest=(bindTip-hand).normalized;
            Vector3 Path(Vector3 start,Vector3 a,Vector3 b,Vector3 c,bool dir){
                Vector3 Mix(Vector3 x,Vector3 y,float k)=>dir?Vector3.Slerp(x,y,k):Vector3.Lerp(x,y,k);
                float change=form==2?.481f:form==3?.584f:.538f;
                var v=Mix(start,a,S(u,.008f,.265f));
                v=Mix(v,b,S(u,dir?.293f:.26f,change));
                v=Mix(v,c,S(u,change,.713f));
                return Mix(v,start,S(u,.713f,.996f));
            }
            grip=Path(hand,cock,thrust,past,false)+shift;
            var forward=Path(rest,wind.normalized,aim.normalized,exit.normalized,true);
            float roll=cut?(form==3?69:form==2?-27:17):0;
            motion=Quaternion.AngleAxis(roll*S(u,.08f,.32f)*(1-S(u,.56f,.895f)),forward)
                *Quaternion.FromToRotation(rest,forward);
        }
        if(brace>0){
            grip+=new Vector3(.12f,.055f,-.152f)*brace;
            motion=Quaternion.Euler(-9*brace,32*brace,0)*motion;
        }
        var restAxis=Quaternion.LookRotation(bindTip-hand,Vector3.up);
        var shaft=motion*restAxis;
        if(impulse.HasValue)shaft=impulse.Value*shaft;
        var axis=shaft*Vector3.forward;
        var rf=Frame(axis,cut?new Vector3(-.45f,-.75f,1):new Vector3(-.27f,.95f,.31f));
        var lf=cut?Frame(Vector3.up,Vector3.forward):Frame(-axis,new Vector3(.89f,.6f,.35f));
        Vector3 shield=new(-.285f,1.025f,.405f);
        var counter=Quaternion.Euler(-5-7*stride,-14-11*strike,6*recovery);
        if(impulse.HasValue)counter=impulse.Value*counter;
        if(brace>0){
            // The shield hub sits 87 mm ahead of the grip. Match the swept
            // defensive capsule, leaving the wrist behind the metal boss.
            counter=Quaternion.Slerp(counter,Quaternion.Euler(-3,0,0),brace);
            shield=CombatMotion.GuardCentre(brace)-counter*Vector3.forward*.087f;
        }
        shield+=new Vector3(-.088f*strike,.092f*Max(0,-strike),-.11f*strike-.083f*stride-.163f*carry)+shift;
        // Give the crossing wrist room to pass over the shield.
        if(cut&&form==3)shield+=new Vector3(-.067f,-.14f,-.079f)*S(u,.206f,.434f)*(1-S(u,.67f,.932f));
        grip=right.Limit(grip,rf);
        // Keep both hands on the pike. Slide the support palm along the shaft
        // before asking the weapon hand to compensate for a short forearm.
        float separation=.425f-.084f*Max(0,strike)+.048f*Max(0,-recovery);
        if(!cut){
            for(int i=0;i<6;i++){
                var slide=grip+axis*separation;
                var correction=left.Limit(slide,lf)-slide;
                if(correction.sqrMagnitude<.0000001f)break;
                separation=Clamp(separation+Vector3.Dot(correction,axis),.276f,.545f);
                slide=grip+axis*separation;
                grip=right.Limit(grip+left.Limit(slide,lf)-slide,rf);
            }
        }
        var l=Vector3.Lerp(cut?shield:grip+axis*separation,new Vector3(-.47f,.928f,.086f),down);
        var r=Vector3.Lerp(grip,new Vector3(.59f,.947f,.087f),down);
        var rightGrip=right.Grip(rf,r,new Vector3(.72f,-1,-.41f),down:down);
        var leftGrip=left.Grip(lf,l,new Vector3(-.73f,-1,-.32f),down:down);
        float error=0;
        if(!cut&&down<.0001f){
            shaft=Frame(leftGrip-rightGrip,shaft*Vector3.up);
            var support=rightGrip+shaft*Vector3.forward*(leftGrip-rightGrip).magnitude;
            error=(support-leftGrip).magnitude;
        }
        var weapon=Place(rightGrip,shaft);
        var guard=Place(leftGrip,counter);
        return new Pose{
            weapon=weapon,shield=guard,
            courtWeapon=Place(rightGrip,shaft*Quaternion.Inverse(restAxis))*Matrix4x4.Translate(-hand),
            courtShield=guard*Matrix4x4.Translate(-ShieldHand),
            edgeBase=weapon.MultiplyPoint3x4(Vector3.forward*(cut?.189f:1.713f)),
            edgeTip=weapon.MultiplyPoint3x4(Vector3.forward*(cut?1.056f:2.23f)),
            rightGrip=rightGrip,leftGrip=leftGrip,gripError=error
        };
    }

    static Matrix4x4 StringPart(Vector3 nock,Vector3 limb){
        var span=limb-nock;
        return Matrix4x4.TRS(nock,Quaternion.LookRotation(span),new Vector3(1,1,span.magnitude));
    }
    static void Strings(ref Pose p){
        float z=-.15f+.095f*(1-p.draw);
        p.stringTop=StringPart(p.nock,p.bow.MultiplyPoint3x4(new Vector3(.125f,.68f,z)));
        p.stringBottom=StringPart(p.nock,p.bow.MultiplyPoint3x4(new Vector3(-.125f,-.68f,z)));
    }
    Pose Bow(float u,float draw,float aim,Vector3 shift,bool attack,bool run,bool dead,float down,Quaternion? impulse=null){
        float relax=1-draw;
        // Draw to the cheek at 57%, loose at 67% and let the fingers follow
        // through behind the jaw as the string returns independently.
        float loose=attack?S(u,.67f,.742f)*(1-S(u,.76f,.985f)):0;
        var tilt=Quaternion.Euler((run?38:26)*(1-aim)-6*aim,-9*(1-aim),-13*(1-aim));
        if(impulse.HasValue)tilt=impulse.Value*tilt;
        var cheek=new Vector3(.145f,1.355f,.115f)+shift;
        var grip=cheek+tilt*new Vector3(-.04f,-.02f,.585f);
        var drawHand=cheek+tilt*new Vector3(-.028f*relax,0,.40f*relax);
        drawHand=Vector3.Lerp(drawHand,cheek+new Vector3(.049f,-.025f,-.077f),loose);
        var lf=Frame(tilt*Vector3.up,tilt*Vector3.forward);
        var rf=Frame(Vector3.up,new Vector3(-.72f,0,1));
        var leftGrip=left.Grip(lf,Vector3.Lerp(grip,new Vector3(-.51f,.91f,.08f),down),new Vector3(-1,-.58f,-.28f),down:down);
        var rightGrip=right.Grip(rf,Vector3.Lerp(drawHand,new Vector3(.53f,.93f,.15f),down),
            new Vector3(.82f,-.88f+1.02f*aim,-.28f-.79f*aim),down:down);
        var socket=leftGrip+tilt*new Vector3(.012f,.02f,-.185f);
        var nock=Vector3.Lerp(rightGrip,socket,Max(loose,down));
        var shot=Frame(leftGrip+tilt*new Vector3(.04f,.02f,0)-nock,tilt*Vector3.up);
        var back=chest.rotation*Quaternion.Inverse(chestBind);
        var p=new Pose{
            bow=Place(leftGrip,tilt),arrow=Place(nock,shot),
            quiver=Place(chest.position+back*new Vector3(-.15f,-.406f,-.216f),
                back*Quaternion.FromToRotation(Vector3.up,new Vector3(.36f,.51f,-.01f))),
            leftGrip=leftGrip,rightGrip=rightGrip,nock=nock,draw=draw,
            arrowVisible=attack&&u>=.06f&&u<.67f&&!dead,
            edgeBase=nock,edgeTip=nock+shot*Vector3.forward*.87f
        };
        Strings(ref p);
        return p;
    }
    readonly Quaternion chestBind;

    // Collapse through the knees first, rotate over the heels, then absorb
    // the landing at the back and shoulder. Released equipment settles separately.
    void Fall(ref Pose p,float u,float down){
        float hit=Sin(PI*S(u,.742f,.93f));
        var roll=Quaternion.Euler(-88*down+4*hit,11*down,9*down);
        var pivot=hips.position;
        hips.rotation=roll*hips.rotation;
        float bottom=Min(hips.position.y-.15f,Min(chest.position.y-.17f,head.position.y-.151f));
        // Keep the authored landing even if an open elbow finishes higher.
        float Low(Side side){
            return Min(side.leg.end.position.y-ankleY,Min(side.leg.mid.position.y-.082f,
                side.SupportHeight()-.078f));
        }
        bottom=Min(bottom,Min(Low(left),Low(right)));
        hips.position+=new Vector3(.138f*down,(-bottom+.038f*hit)*S(u,0,.17f),-.68f*down);
        var delta=Place(hips.position,roll)*Matrix4x4.Translate(-pivot);
        p.leftGrip=delta.MultiplyPoint3x4(p.leftGrip);
        p.rightGrip=delta.MultiplyPoint3x4(p.rightGrip);
        float release=S(u,.275f,.853f);
        Matrix4x4 Drop(Matrix4x4 source,Vector3 ground,Quaternion rotation){
            var pose=delta*source;
            return Place(Vector3.Lerp(pose.MultiplyPoint3x4(Vector3.zero),ground,release),
                         Quaternion.Slerp(pose.rotation,rotation,release));
        }
        if(role==2){
            p.bow=Drop(p.bow,new Vector3(-.68f,.092f,-.86f),Quaternion.Euler(0,67,90));
            p.quiver=delta*p.quiver;
            p.nock=p.bow.MultiplyPoint3x4(new Vector3(.012f,.02f,-.185f));
            p.arrow=delta*p.arrow;
            Strings(ref p);
        }else{
            var before=p.weapon;
            var guard=p.shield;
            p.weapon=Drop(before,new Vector3(.72f,.061f,-.75f),Quaternion.Euler(0,18,86));
            p.shield=Drop(guard,new Vector3(-.58f,.068f,-.73f),Quaternion.Euler(-90,0,15));
            p.courtWeapon=p.weapon*before.inverse*p.courtWeapon;
            p.courtShield=p.shield*guard.inverse*p.courtShield;
            p.edgeBase=p.weapon.MultiplyPoint3x4(Vector3.forward*(role==0?.189f:1.713f));
            p.edgeTip=p.weapon.MultiplyPoint3x4(Vector3.forward*(role==0?1.056f:2.23f));
        }
    }
}
