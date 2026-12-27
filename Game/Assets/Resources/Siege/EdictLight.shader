Shader "Fenghuo/EdictLight" {
 Properties {
   _MainTex("Painted court insignia",2D)="black"{}
   _Row("Centre, min, max, family",Vector)=(195,0,362,0)
   _Action("Time, exit, power, shine",Vector)=(1,1,1,1)
   _Hue("Spark",Color)=(1,.68,.2,1)
   _Nation("Silk",Color)=(.7,.05,.02,1)
 }
 SubShader {
  Cull Off ZWrite Off ZTest Always
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.0
   #include "UnityCG.cginc"
   sampler2D _MainTex;
   float4 _Row,_Hue,_Nation,_Action;
   float beam(float d,float w){return exp2(-abs(d)/w);}
   float spark(float2 p){
      float dotLight=beam(length(p),2.2);
      return dotLight*1.65+beam(p.y,.66)*beam(p.x,9)+beam(p.x,.68)*beam(p.y,5.2);
   }
   float4 frag(v2f_img i):SV_Target{
      float time=_Action.x;
      float2 p=(i.uv-.5)*float2(568,-180);
      float2 src=float2(p.x*(1536./504.)+768,p.y/.392+_Row.x);
      float mask=step(_Row.y,src.y)*step(src.y,_Row.z)*step(0,src.x)*step(src.x,1535);
      float4 art=tex2D(_MainTex,float2(src.x/1536.,1.-src.y/1024.));
      float t=saturate((time-.04)/.75);
      float scroll=smoothstep(.0,.31,time);
      float close=smoothstep(.0,.25,_Action.y);
      float gleam=_Action.w;
      float power=_Action.z;
      float3 bright=lerp(_Hue.rgb,float3(1,.862,.5),.4);
      float reveal=lerp(-249,293,scroll)-p.x-p.y*.4;
      float amber=smoothstep(.12,.7,art.r)*saturate(art.r*2.-art.b*1.7);
      float body=mask*art.a*smoothstep(-8.,29.,reveal)*close;
      float ay=abs(p.y);
      float ax=abs(p.x);
      float sweep=lerp(-221,292,t)-(p.x+.415*p.y);
      float dt=abs(p.y-2.2*sin(.012*p.x+.75*time));
      float silk=smoothstep(0.,42.,ay)*(1.-smoothstep(29.,48.,ay));
      float rim=beam(ay-41.,3.);
      float flare=beam(reveal,13.)*scroll+beam(sweep,23.)*(1.-t);
      // Ivory pinpoints travel along the gold edge. Keep the dark message
      // well under the lettering even at the peak of a summoning flash.
      float polish=(.16+.085*cos(time*4.7+p.x*.07))*amber;
      float3 colour=art.rgb*(1.04+gleam*polish);
      float light=gleam*(flare*(.84*amber+.65*rim+.06)+.32*amber*beam(sweep-11.,4.5));
      colour+=bright*light;
      colour+=.13*_Nation.rgb*(.52+silk)*saturate(1.-art.r*3.);
      float strength=saturate((1.-ax/289.)*2.)*scroll*close*gleam;
      float band=beam(ay-42,9.5)*(.12+.29*flare);
      float shimmer=(1.-smoothstep(1.05,1.75,time))*(.63+.36*cos(time*16.));
      float glints=(spark(float2(p.x-(t*495.-248.),ay-41.))*(1.-t)+
          spark(float2(p.x+162.,p.y+30.))*(.26+shimmer)+
          spark(float2(p.x-193.,p.y-36.))*(.19+.67*shimmer));
      float edge=smoothstep(127.,215.,ax)*beam(dt+.043*ax,22.)*power;
      float wind=beam(p.y-.14*(ax-187.)-7.*sin(.025*p.x+time*5.),1.5)
                +beam(p.y+.14*(ax-187.)+6.*sin(.029*p.x+time*5.),.8);
      float shine=(band+.37*edge+wind*edge*shimmer*.42)*strength;
      float pulse=glints*min(1.25,strength*1.7)*power;
      float glow=saturate(shine+pulse*.65)*smoothstep(283.,263.,ax);
      float3 c=colour*body+bright*(glow*(1.-body)+pulse*.92);
      return half4(c/max(.0001,body+glow*(1.-body)),body+glow*(1.-body));
   }
   ENDCG
  }
 }
}
