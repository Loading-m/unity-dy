Shader "Fenghuo/Patina" {
 Properties {
  [HideInInspector] _Withdraw ("Departure",Float)=0
  _Color("Albedo", Color)=(1,1,1,1)
  _Grain("Mineral grain",2D)="gray"{}
  _Mode("Surface",Float)=0
  _Team("Silk",Color)=(.04,.58,.56,1)
  _Coat("Horse",Color)=(.38,.19,.09,1)
  _Wind("Banner",Float)=0
  _Grounded("Grounded",Float)=0
  _Faces("Faces",2D)="white"{}
  _Silk("Fabric and metal",2D)="white"{}
  _Standards("Faction text",2D)="black"{}
  _Faction("Flag index",Float)=-1
  _PairedTitle("Two-character flag",Float)=0
  _Role("Infantry",Float)=0
 }
 SubShader {
  Tags { "RenderType"="Opaque" }
  CGINCLUDE
   #include "UnityCG.cginc"
   float _Wind, _Grounded, _BattleTime, _Withdraw;
   void Depart(float2 pixel) {
    if(_Withdraw>0)clip(frac(52.982*frac(dot(floor(pixel),float2(.06711056,.00583715))))-_Withdraw);
   }
   struct Input {float4 vertex:POSITION;float3 normal:NORMAL;float4 color:COLOR;float4 atlas:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
   void ShapeStandard(inout Input v, int id, inout float3 nrm) {
    // The high standard uses enlarged silk. Its timber still needs to fit
    // a hand. Scale the radius, never the length, also in the planted pose.
    if(_Wind>.5){
     float size=length(mul((float3x3)unity_ObjectToWorld,float3(0,1,0)));
     float shaft=lerp(1,.45,smoothstep(1.66,2.70,size));
     if(id!=1)v.vertex.xz*=shaft;
     else v.vertex.z+=.025*(1-shaft)*(1-v.atlas.x);
    }
    if(_Wind>.5 && id==1) {
     // PennonBuilder stores distance from the staff and signed height about
     // the resting centre line. Both coordinates stay attached to the weave.
     float u=v.atlas.x, w=v.atlas.y;
     float phase=unity_ObjectToWorld._m03*.32+unity_ObjectToWorld._m23*.21;
     float t=_BattleTime;
     float gust=(.90+.10*sin(t*1.7+phase))*(1-_Grounded);
     float wave=8.1*u-4.75*t+phase+.85*w;
     float fold=14.9*u-6.6*t+phase*1.34-2.4*w;
     float s,c,fs,fc;
     sincos(wave,s,c);sincos(fold,fs,fc);
     float bend=.164*s+.039*fs;
     float du=gust*(bend+u*(1.3284*c+.5811*fc));
     float dw=gust*u*(.1394*c-.0936*fc);
     v.vertex.x+=gust*u*bend;
     v.vertex.y+=(1-_Grounded)*u*(.061*c+.023*fs);
     v.vertex.z+=(1-_Grounded)*u*u*(.047+.021*fc);
     // The normal tilts with each fold. The pole and finial stay rigid.
     nrm=normalize(float3(-1,dw/.73,-du/2.08));
    }
   }
  ENDCG
  Pass {
   Tags { "LightMode"="ForwardBase" }
   Cull Off
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma target 3.5
   #pragma multi_compile_fwdbase nolightmap nodynlightmap nodirlightmap novertexlight
   #pragma multi_compile_instancing
   #pragma multi_compile_fog
   #include "UnityCG.cginc"
   #include "Lighting.cginc"
   #include "AutoLight.cginc"
   UNITY_INSTANCING_BUFFER_START(Units)
    UNITY_DEFINE_INSTANCED_PROP(float4, _Motion)
    UNITY_DEFINE_INSTANCED_PROP(float4, _Combat)
    UNITY_DEFINE_INSTANCED_PROP(float4, _LanceUpper)
    UNITY_DEFINE_INSTANCED_PROP(float4, _LanceFore)
    UNITY_DEFINE_INSTANCED_PROP(float4, _LancePalm)
   UNITY_INSTANCING_BUFFER_END(Units)
   sampler2D _Grain, _Standards, _Faces, _Silk;
   float _Faction, _PairedTitle;
   float4 _Color, _Team, _Coat;
   float _Mode, _Role, _Engaged;

   struct Varying {float4 pos:SV_POSITION;float3 world:TEXCOORD0;float3 n:TEXCOORD1;float4 c:COLOR;float3 local:TEXCOORD2;SHADOW_COORDS(3) UNITY_FOG_COORDS(4) float3 atlas:TEXCOORD5;};

   float2 rot2(float2 v, float a) {
    float c=cos(a), s=sin(a);
    return float2(v.x*c - v.y*s, v.x*s + v.y*c);
   }

   float3 skinJoint(float4 q,float3 v) {
    return v+2.0*cross(q.xyz,cross(q.xyz,v)+v*q.w);
   }
   float3 turnChest(float3 p,float s,float c) {
    return float3(c*p.x+s*p.z,p.y,c*p.z-s*p.x);
   }

   Varying vert(Input v) {
    UNITY_SETUP_INSTANCE_ID(v);
    Varying o;
    float3 p=v.vertex.xyz;
    float3 nrm=v.normal;
    o.local=p;o.atlas=v.atlas.xyz;
    int id=(int)round(v.color.a*255);
    if(_Role>0){
     int bone=id/16;
     id=id%16;
     float4 motion=UNITY_ACCESS_INSTANCED_PROP(Units,_Motion);
     float4 combat=UNITY_ACCESS_INSTANCED_PROP(Units,_Combat);
     float phase=motion.x, move=motion.y, strike=motion.z, guard=motion.w;

     if(_Role>4.5){
      // MountedLancePose solves the actual Court right arm. Motion.w and
      // combat.w are the sin/cos of chest yaw, combat.xyz is the solved fist.
      float run=move, thrust=strike;
      float4 palm=UNITY_ACCESS_INSTANCED_PROP(Units,_LancePalm);
      if(dot(palm,palm)>.5){
       float sn=motion.w, cs=combat.w;
       float3 shift=float3(0,0,.045*thrust);
       if(bone==3){
        float4 upper=UNITY_ACCESS_INSTANCED_PROP(Units,_LanceUpper);
        float4 fore=UNITY_ACCESS_INSTANCED_PROP(Units,_LanceFore);
        float3 shoulder=float3(.272,.475,.005);
        float3 elbow=float3(.385,.205,.055);
        float3 wrist=float3(.27735819,.2665096,.35283597);
        float3 grip=float3(.252,.281,.423);
        float3 a=turnChest(shoulder,sn,cs)+shift+skinJoint(upper,p-shoulder);
        float3 b=combat.xyz+skinJoint(palm,wrist-grip)+skinJoint(fore,p-wrist);
        float3 hand=combat.xyz+skinJoint(palm,p-grip);
        // Blend only in narrow bands across the elbow and cuff. The wrapping
        // fingers follow the shaft as one rigid piece all the way through a sweep.
        float elbowW=smoothstep(-.055,.055,dot(p-elbow,float3(.035861,-.549517,.834712)));
        float palmW=smoothstep(-.03,.023,dot(p-wrist,float3(-.33366,.190663,.923211)));
        p=lerp(lerp(a,b,elbowW),hand,palmW);
        nrm=lerp(lerp(skinJoint(upper,nrm),skinJoint(fore,nrm),elbowW),skinJoint(palm,nrm),palmW);
       }else{
        // The collar and shoulders follow the same rigid pose as the mantle.
        // Blend the lower tunic into the seated hips and fixed stirrups.
        float belt=smoothstep(.12,.455,p.y);
        p=lerp(p,turnChest(p,sn,cs)+shift,belt);
        nrm=lerp(nrm,turnChest(nrm,sn,cs),belt);
       }
      }else if(bone==3){
       // Editor costume sheets have only _Motion and a manually posed lance.
       float3 grip=float3(.252,.281,.423);
       float3 q=p-grip;
       q.yz=rot2(q.yz,radians(38*thrust));
       q.xz=rot2(q.xz,radians(10*thrust));
       p=lerp(p,grip+q+float3(-.035,-.02,.22)*thrust,v.atlas.w);
      }
      if(bone==7){
       float loose=saturate((1.05-p.y)*1.5);
       p.x+=loose*.052*sin(_BattleTime*5.2+phase+p.y*2);
       p.z-=run*.24*loose;
      }
      v.vertex.xyz=p;
     }else{
      float stepTime=_BattleTime*10.8+phase;
      float stride=sin(stepTime)*move;
      float weight=saturate((p.y-.48)*1.55);
      bool melee=_Role<2.5 && combat.w<.5;
      bool cut=_Role==1;
      float recovery=melee?max(combat.y,0):0;
      float chamber=melee?max(-combat.y,0):0;
      float load=melee?max(-strike,0):0;
      float reach=melee?max(strike,0):0;
      // The blade-side shoulder comes forward with the cut. The pike is
      // guided by the opposite shoulder, while the rear hand drives the shaft.
      float waistTwist=melee?((cut?-.37:.235)*strike+(cut?.19:-.103)*recovery+(cut?.14:0)*guard):0;
      float lunge=reach*(cut?.19:.32);
      float plant=melee?saturate(1.55*reach+.53*recovery+.51*chamber):0;
      float3 transfer=float3(0,.048*abs(stride)-max(strike,0)*.087,.104*move+.104*strike);
      if(melee){
       transfer.x=(cut?-.039:-.058)*reach+.028*recovery;
       transfer.y=.045*abs(stride)*(1-plant)-.075*reach-.073*load-.035*recovery;
       transfer.z=.084*move+.67*lunge-.103*load+.042*recovery;
      }

      if(_Role==4&&bone==2){p.z-=.28*saturate(1-p.y*1.18);}
      if(bone==1||bone==2){
       float signLeg=bone==1?1:-1;
       float legFactor=saturate(1-p.y*1.15);
       p.z+=stride*.35*signLeg*legFactor*(1-.84*plant);
       p.y+=max(0.0,cos(stepTime)*signLeg)*move*.16*saturate(1-p.y*1.35)*(1-plant);
       if(melee){
        float knee=saturate(1-abs(o.local.y-.48)*2.65);
        float foot=saturate((.48-o.local.y)*3.2);
        float advance=melee?(cut?.185:.304)*plant:0;
        p.x-=signLeg*(plant*.057+load*.04)*legFactor;
        p.z+=bone==1?advance*(foot+.78*knee):-.077*plant*foot+.045*knee*reach;
        p.y+=bone==1?.049*foot*4*plant*(1-plant):0;
        p.y-=knee*(.054*reach+.048*load);
       }
      }
      if(_Role==3 && (bone==3||bone==4||bone==5)){
       // Sightline-aligned recurve war-bow:
       // Modeled at full draw (pull=1) with cheek nock (.115, 1.355, .085) & bow grip (.075, 1.335, .675).
       float pull=combat.y, pitch=combat.z;
       float relax=1.0-pull;
       float3 nock=float3(.145,1.355,.115);
       float3 q=p;
       if(bone==4){
        // Horn bow limbs dynamically flex under draw tension and snap forward on release!
        float limb=saturate((abs(q.y-1.335)-.16)*1.85);
        q.z+=limb*limb*.095*relax;
       }else if(bone==5){
        // Bowstring center nock travels 0.40m to braced string height while tips follow flexing limbs
        float centerMask=saturate(1.0-abs(q.y-1.355)*1.52);
        float tipMask=1.0-centerMask;
        q.z+=centerMask*.40*relax + tipMask*.095*relax;
        q.x-=centerMask*.028*relax;
       }else if(bone==3){
        // Draw hand travels along arrow line; right elbow relaxes slightly down/out between shots
        float handMask=saturate((q.z+.04)*5.2);
        float elbowMask=saturate((.08-q.z)*3.5)*saturate((q.x-.18)*4.5);
        q.z+=handMask*.40*relax;
        q.x-=handMask*.028*relax;
        q.y-=elbowMask*.075*relax;
       }
       q-=nock;
       float s=sin(pitch),c=cos(pitch);
       q.yz=float2(c*q.y+s*q.z,-s*q.y+c*q.z);
       float follow=bone==4?saturate((p.z-.03)*2.25):1.0;
       p=lerp(p,nock+q,follow);
      }else if(bone==3 || (bone==4 && _Role==2)){
       // Identical rigid transform for the weapon, wrapped fingers and both
       // hands of the pikeman. CombatMotion.Weapon uses these bind points.
       float3 pivot=cut?float3(.29,1.032,.388):float3(.3072,.96,.315816);
       float pitch=(cut?1.26:.59)*strike+(cut?.29:.095)*recovery+.408*chamber;
       float yaw=(cut?-.29:.042)*strike+(cut?.40:-.094)*recovery;
       float3 offset=cut
         ?float3(-.166*strike+.097*recovery,.39*load-.057*strike-.087*recovery,.173*strike-.078*recovery)
         :float3(-.051*strike+.059*chamber,.072*strike+.044*recovery+.071*chamber,
              .185*strike-.106*recovery-.292*chamber);
       p-=pivot;
       p.yz=rot2(p.yz,pitch);
       p.xz=rot2(p.xz,-yaw);
       p+=pivot+offset;
       float3 rotated=nrm;
       rotated.yz=rot2(rotated.yz,pitch);
       rotated.xz=rot2(rotated.xz,-yaw);
       nrm=lerp(nrm,rotated,v.atlas.w);
      }else if(bone==4){
       // Active round-shield block: sweeps across chest/chin on brace, counter-balances on cleave!
       p+=float3(.234,.173,.093)*guard + float3(-.065,-.03,-.05)*max(0.0,strike)*(1.0-guard);
      }
      if(bone==3||bone==4){
       float3 shLocal=o.local;
       float tw=waistTwist*saturate((shLocal.y-.82)*2.4);
       shLocal.xz=rot2(shLocal.xz,-tw);
       float3 shoulder=shLocal+transfer*weight;
       if(melee){
        // Let the elbow lead the wrist on the way up and fold on recovery.
        float elbow=4*v.atlas.w*(1-v.atlas.w);
        shoulder.x+=(bone==3?1:-1)*elbow*(.155*load+.079*recovery+.048*reach);
        shoulder.y+=elbow*(.13*load-.06*recovery);
        weight=lerp(weight,1,v.atlas.w);
       }
       p=lerp(shoulder,p,v.atlas.w);
      }
      if(bone==0||bone==6||bone==7){
       float tw=(waistTwist - combat.x*.22)*saturate((p.y-.82)*2.2);
       p.xz=rot2(p.xz,-tw);
       p+=weight*transfer;
       if(melee)nrm.xz=rot2(nrm.xz,-tw);
      }
      // Hit stagger recoil
      p.z-=weight*.21*combat.x;
      p.y-=weight*.12*combat.x;
      p.x+=weight*.065*combat.x*sin(phase*7.0);
      if(bone==6){p.x+=.066*sin(stepTime+3*p.y);p.z-=move*.241*saturate(1.26-p.y);}
      if(bone==7 && combat.w<.5){
       float loose=saturate((1.45-p.y)*1.55);
       p.x+=loose*.052*sin(_BattleTime*4.2+phase+p.y);
       p.z-=(move*.23+max(0.0,strike)*.11)*loose;
      }
      if((bone==8||bone==9)&&combat.w<.5){
       float hem=saturate((.92-p.y)*2.1);
       p.z+=hem*(stride*.19*(bone==8?1:-1)-move*.11+lunge*.35);
       p.x+=hem*.038*sin(phase+_BattleTime*4+p.z);
      }
      v.vertex.xyz=p;
     }
    }
    ShapeStandard(v,id,nrm);
    if(_Wind>.5 && id==1){
     // Compute the facing per instance here. The fragment has no instance ID.
     float3 along=mul((float3x3)unity_ObjectToWorld,float3(0,0,-1));
     o.local.x=dot(along,UNITY_MATRIX_V[0].xyz)<0?-1:1;
    }
    o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
    o.n=UnityObjectToWorldNormal(nrm);
    o.pos=mul(UNITY_MATRIX_VP,float4(o.world,1));
    o.c=_Color;
    if(_Mode==20){
     o.c.rgb=id==0?_Coat.rgb:(id==1?_Team.rgb:v.color.rgb);
     if(id==0)o.atlas.z=-1;
     if(id==1&&o.atlas.z==0)o.atlas.z=-2;
     if(o.atlas.z==0){
      if(id==10 || (id==13 && v.color.r>.55 && v.color.r>v.color.b*1.12))o.atlas.z=-3;
      else if((id==6 || id==12 || id==13) && p.y>1.15)o.atlas.z=-4;
     }
     o.c.a=(id>=2 && id<=5)?1:0;
    }
    TRANSFER_SHADOW(o);
    UNITY_TRANSFER_FOG(o,o.pos);
    return o;
   }
   float hash(float2 p){p=frac(p*float2(.1031,.11369));p+=dot(p,p.yx+19.19);return frac(p.x*p.y);}
   half4 frag(Varying i, float facing:VFACE):SV_Target {
    Depart(i.pos.xy);
    float3 n=normalize(i.n)*sign(facing);
    float3 p=i.world, v=normalize(_WorldSpaceCameraPos-p),l=normalize(_WorldSpaceLightPos0.xyz);
    float3 h=normalize(v+l);
    float2 uv=abs(n.y)>.63?p.xz:(abs(n.x)>.72?p.zy:p.xy);
    float3 albedo=i.c.rgb;
    float metal=0;
    float3 grain=tex2D(_Grain,uv*.157).rgb;
    float noise=dot(grain-.5,float3(.7,.57,.39));
    float3 emission=0;
    float ao=1;
    if(_Mode<=2){
     // Chamfered ashlar with broken courses, patina and lime mortar
     float2 brick=uv*(abs(n.y)>.63?float2(.5,1):float2(.86,1.85));
     brick.y+=abs(n.y)>.63?0:noise*.026;
     if(abs(n.y)<.63)brick.x+=floor(brick.y)*.5;
     float2 t=frac(brick);
     float2 edge=min(t,1-t);
     float m=min(edge.x*1.64,edge.y);
     float aa=max(.006,fwidth(brick.y)*.34);
     float seams=smoothstep(.005,.025+aa,m);
     float bevel=(smoothstep(.001,.045+aa,m)-smoothstep(.049,.085+aa,m))*(edge.x*1.64<edge.y?sign(t.x-.5):sign(.5-t.y));
     float rock=.75+hash(floor(brick))*.27+noise*.43;
     albedo*=rock*(.44+.56*seams+bevel*.44);
     ao*=.82+.18*saturate((p.y-.56)*1.1+abs(n.y));
     if(abs(n.y)>.63 && abs(p.x)<5.8 && p.z<12) albedo*=1.12-.29*pow(abs(p.x)/6,3);
     if(_Mode==0)albedo*=lerp(float3(.34,.46,.43),1,saturate((p.y+6)*.22+noise));
    }else if(_Mode==3||_Mode==4){
     float w=tex2D(_Grain,uv*float2(1.5,.08)).g;
     albedo*=.81+noise*.31+w*.34+.056*sin(uv.x*81+w*7);
     metal=_Mode==4?.24:.06;
    }else if(_Mode==5||_Mode==15||_Mode==6||_Mode==7){
     metal=_Mode==5?.98:.48;
     albedo*=.79+noise*.46;
     if(_Mode==6||_Mode==7)albedo*=.82+.14*cos(uv.y*22);
    }else if(_Mode==8||_Mode==9){
     if(abs(n.y)<.6 && p.y<3){
      float2 st=float2(p.x*.72,p.y*.071+_Time.y*.49);
      float streak=tex2D(_Grain,st).r+tex2D(_Grain,st*float2(3,1.5)).g;
      albedo=lerp(float3(.12,.4,.53),float3(.86,.99,1),saturate((streak-.69)*1.4));
      emission=albedo*.38;
     }else{
      float2 st=p.xz*.107;
      float a=tex2D(_Grain,st+float2(.047,.013)*_Time.y).g;
      float b=tex2D(_Grain,st*1.72-_Time.y*.035).r;
      albedo=lerp(float3(.045,.17,.26),float3(.23,.61,.65),saturate((a+b-.6)*1.1));
      emission=float3(.75,.91,1)*pow(saturate(a+b-.40),12);
      if(_Mode==9) emission+=.38;
     }
    }else if(_Mode==10) {emission=float3(1,.51,.093)*(.74+.16*sin(_Time.y*6+p.x));}
    else if(_Mode==11 || _Mode==12 || _Mode==13){
     albedo*=.76+noise*.78;
     albedo*=lerp(float3(.44,.52,.68),1,saturate((p.y+7)*.088));
    }else if(_Mode==21){
     // Silk runner, alternating lozenges and a narrow meander woven along the hem.
     float2 tile=abs(frac(float2(p.x/.96,(p.z-38)/1.47)+.5)-.5)*2;
     float diamond=tile.x+tile.y;
     float border=abs(p.x);
     float braid=abs(frac((p.z-38)*.85)-.5);
     float thread=abs(border-4.1+braid*.53);
     float inlay=1-smoothstep(.017,.045,thread);
     inlay+=.55*(1-smoothstep(.02,.043,abs(border-4.35)));
     inlay+=.18*(1-smoothstep(.015,.050,abs(diamond-.74)));
     float3 ground=lerp(float3(.40,.025,.042),float3(.17,.011,.034),smoothstep(3.63,3.68,border));
     albedo=lerp(ground,float3(.94,.53,.15),saturate(inlay))*(.96+noise*.36);
     metal=saturate(inlay)*.72;
     emission=albedo*.10;
    }else if(_Mode==20){
     metal=i.c.a;
     if(i.atlas.z>.5 && i.atlas.z<1.5){
      albedo=tex2D(_Faces,i.atlas.xy).rgb*.88;
      emission+=albedo*.145;
      metal=.015;
     }else if(i.atlas.z>1.5){
      float3 tex=tex2D(_Silk,i.atlas.xy).rgb;
      if(i.atlas.y>.5){
       albedo=tex*1.32;
       metal=i.atlas.x>.5?.72:.48;
       emission=tex*.094;
      }else{
       albedo=i.atlas.x>.5?tex:lerp(i.c.rgb*.82,tex,.45);
       metal=.08;
      }
     }else if(i.atlas.z < -2.5 && i.atlas.z > -3.5){
      // Smooth warm skin shading on neck, ears and fingers matching _Faces portrait skin!
      albedo*=.89;
      emission+=albedo*.135;
      metal=.015;
     }else if(i.atlas.z < -3.5){
      // Silky anisotropic sheen on guofeng hair & beard locks (eliminates chalky polygon bands!)
      float hairBand=pow(saturate(1.0-abs(h.y-.18)),8.0);
      albedo*=.92+.05*noise;
      emission+=albedo*hairBand*.18 + float3(.16,.15,.18)*hairBand*.14;
      metal=.06;
     }else{
      float2 fibre=float2(i.local.z+i.local.x*.47,i.local.y);
      float nap=tex2D(_Grain,fibre*float2(.87,4.26)).b;
      float fleck=tex2D(_Grain,fibre*.8).g;
      albedo*=.86+.17*fleck+.085*nap;
      if(i.atlas.z<-.5){
       albedo*=.86+.18*saturate(n.y+.29)+.18*fleck;
       if(i.atlas.z> -1.5){
        float sheen=pow(saturate(1-abs(dot(n,v))),2.2)*.095;
        albedo=albedo*(.86+.18*nap)+sheen;
       }else albedo*=.88+.065*sin(31*i.local.x+21*i.local.y+fleck);
      }
      if(metal>.8)albedo*=.93+.06*noise;
     }
    }
    // Reflected lantern light behind the gate and its warm falloff on the guards.
    if(p.z>13.12 && p.z<19 && abs(p.x)<5.8 && p.y<6.4){
     float3 lamp=float3(4.17-abs(p.x),3.31-p.y,15.37-p.z);
     emission+=albedo*float3(1,.69,.33)*(1.4/(1+.18*dot(lamp,lamp)));
    }
    // Thin silk transmits the back light. Do not let the static shadow from
    // the rest pose cut across the moving tip when looking into the wind.
    bool cloth=(_Wind>.5 && _Faction>=0 && i.atlas.z< -1.5 && i.atlas.z> -2.5);
    float shadow=cloth ? 1.0 : SHADOW_ATTENUATION(i);
    float ndl=saturate(dot(n,l));
    if(cloth)ndl=max(ndl,.28*abs(dot(n,l)));
    float rim=pow(1-saturate(dot(n,v)),3);
    float spec=pow(saturate(dot(n,h)),lerp(14,52,metal));
    float3 light=float3(.29,.331,.429)+float3(.225,.209,.178)*(n.y*.5+.5);
    light+=_LightColor0.rgb*(ndl*.87+.10)*shadow;
    if(_Mode==20)albedo*=.89;
    float3 color=albedo*light*ao+_LightColor0.rgb*shadow*spec*(.045+metal*.88);
    color+=rim*(.071+.42*metal)*float3(1,.77,.44)+emission;
    if(cloth){
      float2 panel=i.atlas.xy;
      // A narrow pressed hem in the same dye. The only marking is the nation.
      float edge=min(panel.x*2.08,(1-panel.x-abs(panel.y))*.69);
      float aa=max(.002,fwidth(edge)*.58);
      float hem=1-smoothstep(.027-aa,.027+aa,edge);
      float roll=1-smoothstep(.010-aa,.010+aa,edge);
      color=color*(.93-.31*hem)+i.c.rgb*(.062+.17*roll);
      float2 glyph=float2((panel.x-lerp(.235,.296,_PairedTitle))*i.local.x,panel.y);
      glyph=glyph*lerp(float2(2.32,.84),float2(1.795,.644),_PairedTitle)+.5;
      float2 lookup=clamp(glyph,.022,.978);
      lookup.x=(lookup.x+_Faction)*.25;
      float inside=step(max(abs(glyph.x-.5),abs(glyph.y-.5)),.48);
      float written=inside*tex2D(_Standards,lookup).r;
      color=lerp(color,float3(1,.938,.713)*(.88+.2*ndl),written);
    }
    UNITY_APPLY_FOG(i.fogCoord,color);
    return half4(color,1);
   }
   ENDCG
  }
  Pass {
   Name "ShadowCaster"
   Tags {"LightMode"="ShadowCaster"}
   ZWrite On ZTest LEqual
   CGPROGRAM
   #pragma target 3.5
   #pragma vertex shadowVertex
   #pragma fragment shadowFragment
   #pragma multi_compile_shadowcaster
   #pragma multi_compile_instancing
   struct ShadowVarying { V2F_SHADOW_CASTER; };
   ShadowVarying shadowVertex(Input v) {
    UNITY_SETUP_INSTANCE_ID(v);
    float3 surface=v.normal;
    ShapeStandard(v,(int)round(v.color.a*255),surface);
    v.normal=surface;
    ShadowVarying o;
    TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
    return o;
   }
   half4 shadowFragment(ShadowVarying i) : SV_Target { Depart(i.pos.xy); SHADOW_CASTER_FRAGMENT(i) }
   ENDCG
  }
 }
 Fallback "Diffuse"
}
