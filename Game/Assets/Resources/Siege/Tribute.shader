Shader "Fenghuo/Tribute" {
 Properties {
  _Faction("Armour", Color)=(.1,.4,.58,1)
  _Flame("Foil", Color)=(1,.64,.21,1)
  _Play("Age, energy, opening, shine", Vector)=(1,1,1,1)
 }
 SubShader {
  Cull Off ZWrite Off ZTest Always
  Pass {
   CGPROGRAM
   #pragma target 3.0
   #pragma vertex vert_img
   #pragma fragment paint
   #include "UnityCG.cginc"
   float4 _Play;
   float4 _Faction, _Flame;
   float rand2(float2 p){
    p=frac(p*float2(.1031,.11369));p+=dot(p,p.yx+19.19);
    return frac(p.x*p.y);
   }
   float s(float d,float w){return 1-smoothstep(0,max(.01,w),d);}
   float star(float2 p){
    float2 u=abs(p);
    return s(length(u),2.7)*1.36+s(u.y,1.57)*s(u.x,16)+s(u.x,.94)*s(u.y,8)+.36*s(length(u),8.1);
   }
   // All drawing here uses premultiplied components, then resolves once for IMGUI.
   void layer(inout float4 dst,float3 rgb,float a){
    a=saturate(a);
    dst=dst*(1-a)+float4(rgb*a,a);
   }
   float engraving(float2 p){
    p=float2(abs(p.x),p.y);
    float2 cell=frac((p+float2(2,1.5))/13)-.5;
    float d=abs(cell.x)+abs(cell.y);
    return s(abs(d-.41),.055)+.45*s(abs(d-.23),.04);
   }
   half4 paint(v2f_img i):SV_Target{
    float2 p=(i.uv-.5)*float2(568,198);
    float t=_Play.x;
    float energy=_Play.y;
    float open=saturate(_Play.z);
    float shine=_Play.w;
    float3 gold=lerp(float3(1,.63,.195),_Flame.rgb,.51);
    float3 pale=lerp(float3(1,.966,.75),_Flame.rgb,.12);
    float3 silk=max(float3(.04,.035,.05),_Faction.rgb);
    float ax=abs(p.x),ay=abs(p.y);
    float sparkle=exp(-3.1*max(t-.14,0))*(.58+energy);
    float travel=frac(t*.533-.08);
    float path=-276+552*travel;
    float flare=s(abs(p.x-p.y*.72-path),56);
    float4 o=0;
    // Warm reflected light, a radial fan and an initial flash behind the wings.
    float2 a=float2(ax,p.y);
    float2 origin=a-float2(121,3);
    float theta=atan2(origin.y,origin.x+.0001);
    float beam=pow(saturate(.5+.5*sin(theta*32+sin(theta*15)+.52*t)),8);
    float halo=s(length(origin*float2(.55,1)),94)*s(ay-38,61);
    float h=halo*(.27+.47*energy+.55*beam*sparkle)*shine;
    h+=s(length(float2(ax*.31,ay)*float2(1,.88)),82)*.23;
    layer(o,lerp(silk,gold,.56+beam*.33)*1.31,h);
    // Seven curved, individually delayed feathers on each side.
    if(ax>121){
     [unroll]for(int k=0;k<7;k++){
      float n=k/6.;
      float spread=saturate(open*1.37-.34*n);
      float x0=152+22*n;
      float x1=x0+(77+29*n)*(.65+.35*spread);
      float u=saturate((ax-x0)/(x1-x0));
      float y0=-34+n*44;
      float lift=(n*87-23)*spread;
      float spine=y0+lift*u*u+sin(u*3.14159)*(11-12*n)+u*(3+sin(t*3.1-2*n)*2.4);
      float width=1.1+14*(1-u*u)*(.81+.19*spread);
      float dy=p.y-spine;
      float d=max(max(x0-ax,ax-x1),abs(dy)-width);
      float groove=s(abs(dy-.8),1.1);
      float edge=s(abs(d+.97),1.6);
      float3 base=lerp(silk*.43,float3(.075,.024,.044),u);
      base+=silk*.41*saturate(dy/width+.55);
      base=lerp(base,gold*(.41+.52*n),s(abs(d+3.3),2.55));
      base=lerp(base,lerp(gold,pale,saturate(u*u+flare)),edge+.38*groove);
      base+=pale*shine*(sparkle*.57+flare*.8)*edge;
      layer(o,base,s(d,.84)*spread);
      float spark=star(a-float2(x1,y0+lift+3+sin(t*3.1-2*n)*2.4));
      layer(o,pale*1.58,spark*shine*(.54+.44*sin(t*6+k*4.3))*spread*(.33+energy));
     }
    }
    // Deep lacquer, silk brocade and bevelled cloud corners.
    float side=ax+max(0,ay-20)*.76;
    float bd=max(ay-41,side-207);
    float relief=engraving(p)*.067+rand2(floor(p*2))*.024;
    float3 base=float3(.039,.026,.054)+silk*(.095+relief+.18*pow(saturate(ax/205),3));
    base+=float3(.049,.028,.018)*s(abs(p.y-35),31);
    float3 metal=lerp(gold*.42,pale,saturate(.62+.22*cos(.133*p.x)+.26*sin(p.y*.69)+.52*flare));
    layer(o,float3(.036,.018,.022),s(bd-2.2,1.3));
    layer(o,metal,s(bd-.66,1));
    layer(o,base,s(bd+1.55,.64));
    layer(o,gold*.77,s(abs(bd+4.1),.87));
    layer(o,metal,s(abs(bd+6.6),.63)*s(174-ax,21));
    if(bd<-2){
     float2 d=float2(ax-180,ay-20);
     float curl=abs(length(d)-6.4-1.67*atan2(d.y,d.x+.001));
     float trim=s(curl,1.55)+s(abs(ay-31.3),.843)*s(abs(ax-158),28);
     layer(o,metal,trim*.94);
     o.rgb+=pale*flare*.138*shine;
    }
    // Stepped gilt lozenge, a border like a carved seal and vertical tassels.
    float2 badge=p-float2(-154,0);
    float2 b=abs(badge);
    float seal=max(max(b.x,b.y)-32.5,b.x+b.y-44);
    layer(o,metal,s(seal-.51,1.06));
    layer(o,silk*.58+float3(.028,.025,.038),s(seal+2.24,.9));
    layer(o,gold,s(abs(seal+6),.97));
    layer(o,gold,s(abs(b.x+b.y-48),.94)*s(max(b.x,b.y)-29,2));
    float edgeLight=s(abs(ay-41),1.25)*s(ax-177,19);
    float shineTrack=s(abs(p.x-path),66)*edgeLight;
    float glint=star(float2(p.x-path,ay-41))*s(ax-165,24);
    float rim=glint+shineTrack+star(float2(ax-190,ay-40))*(.68+.27*sin(t*5.1));
    layer(o,pale*1.76,rim*shine);
    float bars=s(abs(p.y-.6),.77)*s(abs(p.x-20)-85,43);
    layer(o,gold,bars*.38);
    o.rgb/=max(.0001,o.a);
    return half4(o.rgb,o.a);
   }
   ENDCG
  }
 }
}
