Shader "Fenghuo/Radiance" {
 Properties { _Blend("Destination",Float)=1 }
 SubShader {
 Tags {"Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True"}
 Pass {
  Cull Off ZWrite Off Blend SrcAlpha [_Blend]
  CGPROGRAM
  #pragma target 3.0
  #pragma vertex vert
  #pragma fragment frag
  #include "UnityCG.cginc"
  struct In { float4 vertex:POSITION;float4 uv:TEXCOORD0;half4 c:COLOR; };
  struct Out { float4 pos:SV_POSITION;float4 uv:TEXCOORD0;half4 c:COLOR; };
  Out vert(In v){Out o;o.pos=UnityObjectToClipPos(v.vertex);o.uv=v.uv;o.c=v.c;return o;}
  float _ImpactClock;
  float grain(float2 p){
   float3 q=frac(p.xyx*float3(.1031,.1030,.0973));
   q+=dot(q,q.yzx+33.33);
   return frac((q.x+q.y)*q.z);
  }
  float swirl(float2 p){
   float2 g=floor(p),u=frac(p);
   u=u*u*(3.-2.*u);
   return lerp(lerp(grain(g),grain(g+float2(1,0)),u.x),
               lerp(grain(g+float2(0,1)),grain(g+1.),u.x),u.y);
  }
  half4 frag(Out i):SV_Target{
   float d=dot(i.uv.xy,i.uv.xy);
   float a=saturate(1-d);
   if(i.uv.z==1)i.c.a*=a*a*a;
   if(i.uv.z==2)i.c.a*=a*(.4+.6*a);
   // Styles 3 and 4 use a per-instance phase, held still during pause.
   // A broad curl, smaller eddies and a sunlit upper edge break up the dust.
   UNITY_BRANCH if(i.uv.z>2.5 && i.uv.z<3.5){
    float2 p=i.uv.xy;
    float2 u=p*2.35+float2(i.uv.w*39.,i.uv.w*5.-_ImpactClock*.66);
    float n=swirl(u)*.58+swirl(u*2.31)*.29+swirl(u*5.1)*.13;
    float cloud=saturate((1.-d)*1.24+n*.88-.61);
    i.c.rgb*=.80+.32*n+.34*p.y;
    i.c.a*=cloud*cloud*(3.-2.*cloud)*saturate(a*4.);
   }
   UNITY_BRANCH if(i.uv.z>3.5 && i.uv.z<4.5){
    // Flame direction is supplied by the shaft / airflow, root at uv.y=-1.
    float h=i.uv.y*.5+.5;
    float2 p=float2(i.uv.x*1.67+i.uv.w*7.,h*3.29-_ImpactClock*6.8+i.uv.w*23.);
    float wind=swirl(p*.77)-.5;
    float edge=swirl(p*2.36+wind)*.63+swirl(p*4.87)*.37;
    float r=abs(i.uv.x+wind*h*.93);
    float core=1.-h-r*(1.37-h*.31)+(.49-edge)*(.34+h*.72);
    float rim=smoothstep(.008,.24,h+(edge-.61)*.13-.172*r*r);
    float coverage=smoothstep(-.12,.13,core)*rim*(1.-smoothstep(.81,1.,h))
       *(1.-smoothstep(.69,1.,abs(i.uv.x)));
    float3 shell=lerp(float3(.62,.016,.004),float3(1.,.147,.023),smoothstep(0.,.31,core));
    float3 heart=lerp(float3(1.,.34,.018),float3(1.,.95,.53),smoothstep(.51,.84,core));
    i.c.rgb*=lerp(shell,heart,smoothstep(.23,.51,core));
    i.c.a*=coverage;
   }
   if(i.uv.z>4.5){
    float across=saturate(1.-i.uv.x*i.uv.x);
    i.c.a*=across*across*saturate(1.-i.uv.y*.82);
   }
   return i.c;
  }
  ENDCG
 }
 }
}
