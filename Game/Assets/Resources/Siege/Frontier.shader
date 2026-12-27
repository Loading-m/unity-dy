Shader "Fenghuo/Frontier" {
 Properties {
   _Color("Surface",Color)=(1,1,1,1)
   _Mode("Material group",Float)=0
   _Grain("Aggregate",2D)="gray"{}
   _Loam("Soil slope, albedo and compaction",2D)="gray"{}
 }
 SubShader {
  Tags { "RenderType"="Opaque" }
  Pass {
   Tags { "LightMode"="ForwardBase" }
   Cull Off
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma target 3.5
   #pragma multi_compile_fwdbase nolightmap nodynlightmap nodirlightmap novertexlight
   #pragma multi_compile_fog
   #include "UnityCG.cginc"
   #include "Lighting.cginc"
   #include "AutoLight.cginc"
   sampler2D _Grain, _Loam;
   float4 _Color;
   float _Mode;
   struct Vertex {float4 vertex:POSITION; float3 normal:NORMAL;};
   struct V {float4 pos:SV_POSITION;float3 world:TEXCOORD0;float3 n:TEXCOORD1;SHADOW_COORDS(2) UNITY_FOG_COORDS(3)};
   V vert(Vertex v){
       V o;
       o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
       o.n=UnityObjectToWorldNormal(v.normal);
       o.pos=UnityObjectToClipPos(v.vertex);
       TRANSFER_SHADOW(o);
       UNITY_TRANSFER_FOG(o,o.pos);
       return o;
   }
   float hash21(float2 v){float3 p=frac(v.xyx*float3(.1031,.1030,.0973));p+=dot(p,p.yzx+33.33);return frac((p.x+p.y)*p.z);}
   float ridge(float v,float width,float blur){
       return 1-smoothstep(width,width+blur,abs(v));
   }
   // Oblique, irregularly spaced wheel furrows. Shallow shoulders catch light,
   // with a locally packed, darker track between them.
   float rut(float x,float halfSpread,float fade,float aa,out float slope){
       float q=abs(x)-halfSpread;
       float base=ridge(q,.037,.084+aa);
       float lip=ridge(abs(q)-.143,.014,.048+aa);
       slope=-sign(q)*sign(x)*ridge(abs(q)-.092,.017,.07+aa)*fade;
       return (lip*.115-base*.244)*fade;
   }
   half4 frag(V i,float facing:VFACE):SV_Target{
       float3 p=i.world;
       float3 n=normalize(i.n)*sign(facing);
       float3 eye=normalize(_WorldSpaceCameraPos-p);
       float3 sun=normalize(_WorldSpaceLightPos0.xyz);
       float2 uv=abs(n.y)>.58?p.xz:(abs(n.x)>.68?p.zy:p.xy);
       float3 c=_Color.rgb;
       float3 g=tex2D(_Grain,uv*.141).rgb-.5;
       float3 wide=tex2D(_Grain,uv*.023).rgb-.5;
       float3 chips=tex2D(_Grain,uv*.57).rgb-.5;
       float3 add=0;
       float ao=1,shine=.014;
       float fuzz=.62*g.x+.41*g.y+.26*chips.g;
       float aa=min(.51,length(fwidth(uv)));
       [branch]if(_Mode==14){
           // This branch is exclusive to earth meshes. The bridge, three
           // raised seals and the gate sill have independent materials.
           float2 q=p.xz;
           float2 t=q/12+float2(wide.x,wide.y)*.027;
           float4 soil=tex2D(_Loam,t);
           float4 crumb=tex2D(_Loam,mul(float2x2(.63,.81,-.81,.63),q*.158));
           float wheelX=q.x+sin(.147*q.y)*.46+.16*g.x+.04*g.y;
           float dx,dx2,dx3;
           float main=rut(wheelX, .83,saturate(.83+.69*wide.y+.26*g.y),aa,dx);
           float drift=1.94*sin(.081*q.y);
           float side=rut(wheelX+6.51+drift, .782,saturate(.47+wide.x+g.y*.31),aa,dx2);
           float third=rut(wheelX-6.39+1.8*sin(.132*q.y),.795,saturate(.38-wide.z+fuzz),aa,dx3);
           float dc=abs(q.x);
           float margin=smoothstep(8,16,dc+wide.x*4);
           float track=1-smoothstep(1.5,3.2,abs(wheelX)+.4*g.x);
           float nearWall=min(abs(q.y-12.3),abs(q.y-18.6));
           float foot=1-smoothstep(.24,2.53,nearWall+.54*g.y);
           float2 wagon=float2(abs(dc-22),min(abs(q.y-27),abs(q.y-46)));
           wagon.y=min(wagon.y,min(abs(q.y-67),abs(q.y-86)));
           float coal=1-smoothstep(1.18,3.14,length(wagon)+.69*g.x+.23*chips.g);
           float mud=saturate(.33+wide.x+fuzz*.56+.46*soil.a-.29*track+.46*margin);
           float3 dry=float3(.631,.549,.431);
           float3 damp=float3(.385,.328,.266);
           float3 clay=lerp(dry,damp,mud);
           // Dried mud, crushed charcoal and cooler sediment on the river bank.
           if(p.z<10)clay*=float3(.93,.96,1);
           if(p.z>58)clay*=float3(1.026,.966,.918);
           c=lerp(clay,float3(.168,.151,.137),saturate(coal*.83+.35*foot*margin));
           c*=.985+.24*wide.y+.17*g.x+.19*g.y+1.01*(soil.b-.55)+.34*(crumb.b-.55);
           c*=1+main+side+third+.051*track;
           ao*=1-.12*foot;
           float2 grad=(soil.rg-.5)*1.04+(crumb.rg-.5)*.47;
           grad.x+=.35*(dx+dx2+dx3);
           n=normalize(n+float3(grad.x,0,grad.y));
           shine=.009;
       }else if(_Mode==0||_Mode==2){
           // Compacted layers, old shuttering and localized loss of the fine render.
           float h=uv.y+g.x*.056+wide.x*.244+chips.g*.03;
           float band=h*4.9;
           float seam=ridge(frac(band)-.5,.015,.137+aa*2);
           float s0=hash21(float2(floor(band),1.3));
           float stripe=tex2D(_Grain,float2(uv.x*.33,h*.038)).g;
           float plaster=smoothstep(.092,.22,wide.y+.7*g.x+.29*chips.g+.1*g.y);
           float wet=1-smoothstep(.61,2.46,p.y+.42*fuzz);
           float crumbled=smoothstep(.08,.36,-wide.x-g.x-.4*chips.y);
           c*=1+fuzz*.31+.29*wide.x-.41*wet+.29*chips.g;
           c*=.946+.102*s0-.137*seam*(.44+stripe)-.19*crumbled;
           // Vertical wash below the parapet and localized soot under split planks.
           float wash=tex2D(_Grain,float2(uv.x*.184,uv.y*.022)).r;
           c*=1-.21*saturate((wash-.42)*2.79)*smoothstep(.66,4.11,p.y+fuzz);
           c*=.945+.14*tex2D(_Grain,uv*.041).r;
           if(p.z>11.98&&p.z<19.2){
               float2 uvBurn=float2((abs(p.x)-7.08)*.51,(p.y-2.84)*.41);
               float charred=1-smoothstep(.061,1.14,length(uvBurn)+.55*fuzz);
               c*=1-.57*charred;
           }
           if(_Mode==0)c=lerp(c,c*float3(1.21,1.25,1.27),plaster*.71);
           else c=lerp(c,c*float3(.58,.54,.46),crumbled);
           c*=.94+.14*stripe;
           shine=.007;
       }else if(_Mode==3||_Mode==4||_Mode==15){
           float2 board=_Mode==15?uv.yx:uv;
           if(_Mode!=15&&abs(n.y)>.65)board=uv.yx;
           float3 fibre=tex2D(_Grain,board*float2(1.13,.131)).rgb;
           float wave=tex2D(_Grain,board*float2(.47,.053)).r;
           float cut=tex2D(_Grain,float2(board.x*2.6+wave*.31,board.y*.084)).r;
           float streak=smoothstep(.16,.32,cut+.14*g.b);
           float dust=saturate(.57*wide.x+.31+fuzz*.73);
           c*=.69+.32*fibre.r+.13*fibre.g+.21*wave+.25*chips.y;
           c*=.7+.30*streak;
           if(_Mode==4){
               float wear=smoothstep(.068,.26,.28-fibre.x*.526+g.y*.48+wide.x*.51);
               c=lerp(c,c*float3(.9,1.16,1.41),wear);
           }
           if(_Mode==15){
               c*=.97+.065*streak;
               float stains=tex2D(_Grain,uv*float2(.067,.037)).r;
               float2 scars=tex2D(_Grain,uv*float2(.084,1.94)).rg;
               float slivers=smoothstep(.62,.81,scars.x+.19*g.g);
               float ruts=abs(abs(p.x+.46*sin(.147*p.z)+.16*g.x+.04*g.y)-.83);
               float oldWear=1-smoothstep(.044,.21+aa,ruts);
               c=lerp(c,float3(.493,.418,.327),dust*.51);
               oldWear*=smoothstep(.23,.69,stains+.38*wide.x+.47*g.y);
               c*=.83+.23*stains-.14*slivers*(1-smoothstep(.025,.095,aa))+.055*oldWear;
               c*=.93+.22*fuzz+.11*wide.x+.155*chips.g;
               // Mesh gaps already separate the flat planks. Shadow bevels
               // only at real edges, never over the full width of each board.
               c*=1-.18*smoothstep(.41,.73,stains+.21*wide.y+.35*fuzz);
               c*=1-.24*smoothstep(11.5,15.7,abs(p.x)+1.9*fuzz);
           }else{
               c*=.71+.29*saturate((p.y-.58)*.79+fuzz);
               if(abs(p.x)<4.47&&p.z>12.28&&p.z<13.55&&abs(n.z)>.69){
                   // Vertical oak leaves. Wear follows the moving boards, not the wall.
                   float u=mul(unity_WorldToObject,float4(p,1)).x-.2755;
                   float cutline=abs(frac(u/.551+.5)-.5);
                   c*=.79+.26*hash21(float2(floor(u/.551+.5),11));
                   c*=.49+.51*smoothstep(.008,.048+aa*.54,cutline);
                   float scorch=1-smoothstep(.32,1.7,length(float2(p.x,(p.y-1.9)*1.24))+.54*fuzz);
                   c*=1-.35*scorch;
               }
           }
           shine=_Mode==15?.011:.021;
       }else if(_Mode==5||_Mode==13){
           c*=1+.34*fuzz+.16*chips.y;
           if(abs(p.y-.62)<.049) {
               float silt=saturate(.19+.63*g.x+wide.y*.66+chips.g*.38);
               c=lerp(c,float3(.298,.248,.198),silt);
               c*=.87+.23*wide.x+.141*chips.y;
           }
           if(_Mode==5)c=lerp(c,float3(.247,.299,.253),smoothstep(.11,.286,g.x+.44*chips.y+wide.y)*.65);
           else c=lerp(c,float3(.336,.217,.148),smoothstep(.14,.42,g.x+chips.g*.61)*.58);
           shine=_Mode==5?.18:.113;
       }else if(_Mode==6){
           float row=frac(p.y*8.6+fuzz*.06);
           c*=.73+.22*smoothstep(.01,.24+aa,row)+.36*fuzz+.19*wide.y;
           shine=.057;
       }else if(_Mode==8){
           float2 drift=p.xz*float2(.044,.23);
           float a=tex2D(_Grain,drift+float2(_Time.y*.021,.001)).r;
           float b=tex2D(_Grain,drift*1.86-float2(_Time.y*.047,.021)).g;
           c=lerp(float3(.137,.242,.241),float3(.405,.509,.471),saturate(.53+(a+b-.9)*.61));
           c+=pow(saturate(a*b*1.49),6)*.28;
           shine=.091;
       }else if(_Mode==10){
           add=float3(.81,.255,.046)*(.67+.28*sin(_Time.y*3.29+p.x*26+p.y*21));
       }else if(_Mode==12){
           c*=1+.39*fuzz;
           if(p.y>3){
               float leaf=tex2D(_Grain,uv*.73).g;
               clip(leaf-.32);
               c*=.76+.34*leaf;
           }
           c*=.77+.23*saturate(n.y+.38);
       }else{
           float4 stone=tex2D(_Loam,uv*.122);
           c*=.948+.41*fuzz+.25*wide.x+.36*(stone.b-.51);
           if(_Mode==16){
               float worn=smoothstep(.12,.34,wide.y+.7*g.x+.42*g.y);
               c=lerp(c,float3(.293,.244,.174),worn*.66);
               n=normalize(n+float3(stone.r-.5,0,stone.g-.5)*.49);
           }
           if(_Mode==11){
               float rubble=tex2D(_Grain,uv*float2(.202,.044)).r;
               c*=.91+.25*wide.x+.36*(rubble-.52);
               c*=lerp(float3(.34,.49,.47),1,saturate((p.y+4.2)*.22));
           }
           if(_Mode==7)c*=.76+.24*saturate((p.y-.54)*1.8+abs(n.y));
       }
       float lit=saturate(dot(n,sun));
       float shade=SHADOW_ATTENUATION(i);
       float3 halfDir=normalize(eye+sun);
       float spec=pow(saturate(dot(n,halfDir)),26)*shine;
       float3 ambient=lerp(float3(.265,.282,.321),float3(.532,.565,.591),n.y*.5+.5);
       float under=1-smoothstep(.6,1.28,p.y+.21*fuzz);
       if(abs(n.y)<.56)ao*=1-.261*under;
       float3 color=c*ambient*ao+_LightColor0.rgb*(c*(.068+.727*lit)+spec)*shade;
       color+=add;
       UNITY_APPLY_FOG(i.fogCoord,color);
       return half4(color,1);
   }
   ENDCG
  }
  UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
 }
 Fallback "Diffuse"
}
