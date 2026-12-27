Shader "Fenghuo/CampPBR" {
 Properties {
    _MainTex ("原色", 2D) = "white" {}
    [Normal] _BumpMap ("布面与木饰法线", 2D) = "bump" {}
    _MetallicGlossMap ("金属度 R 光滑度 A", 2D) = "black" {}
    [HideInInspector] _Door ("门帘位置、种类、进度", Vector) = (0,0,0,0)
    [HideInInspector] _Cutaway ("视线退隐", Range(0,.9)) = 0
 }
 SubShader {
    Tags {"RenderType"="Opaque" "Queue"="Geometry"}
    CGINCLUDE
    #include "UnityCG.cginc"
    half _Cutaway;
    // xy = measured threshold in world XZ, z = command / west / east,
    // w = lift. Only the three occupied tents receive a non-zero value.
    float4 _Door;
    void raiseFlap(inout float4 vertex) {
        if(_Door.w<=0)return;
        float3 p=mul(unity_ObjectToWorld,vertex).xyz;
        p.xz-=_Door.xy;
        float x=abs(p.x);
        if(x>2.46 || p.z<-.86 || p.z>2.54 || p.y>3.45)return;
        // The central pole is continuous right across the wall. Slide its
        // halves behind the tied drapes (partCurtain) rather than bending it.
        float3 shift=0;
        float depth=1-smoothstep(.56,1.21,p.z);
        // The western shelter raises its woven awning. The eastern canopy
        // gathers its roll first and distributes that pull over the roof.
        if(_Door.z>1.5){
            // Keep the neighbouring rainfly anchored. Its triangles extend
            // forward of the threshold and need a soft falloff there too.
            float roof=(1-smoothstep(.68,2.45,x))*(1-smoothstep(.68,2.53,p.z));
            roof*=smoothstep(-.86,0,p.z);
            // Leave the supply racks and side poles planted on the ground.
            roof*=1-smoothstep(.79,1.14,x)*(1-smoothstep(1.42,1.98,p.y));
            shift.y=1.04*roof*smoothstep(1.00,1.40,p.y)*(1-smoothstep(1.42,3.41,p.y));
        }else if(_Door.z>.5){
            float awning=(1-smoothstep(.92,1.81,x))*(1-smoothstep(.70,1.60,p.z));
            shift.y=.51*awning*smoothstep(1.38,2.05,p.y)*(1-smoothstep(2.15,3.42,p.y));
        }
        float draw=(1-smoothstep(.46,.98,x))*smoothstep(.04,.33,x);
        shift.x=sign(p.x)*.20*draw*depth*(1-smoothstep(1.93,2.66,p.y));
        vertex.xyz+=mul((float3x3)unity_WorldToObject,shift*_Door.w);
    }
    void partCurtain(float3 world){
        if(_Door.w<=0)return;
        float2 p=world.xz-_Door.xy;
        // Restrict the opening to the actual entrance. The back and
        // furnishings are preserved and darkened, leaving an interior.
        if(p.y<-.26 || p.y>1.15 || world.y<.638)return;
        float top=smoothstep(2.21,2.64,world.y);
        float span=_Door.z<.5?.72:.58;
        // The lintel slides first. At full extension its tips are hidden
        // behind the red ties to either side of the commander's entrance.
        if(_Door.z<.5 && world.y>1.70 && world.y<1.83 && p.y<.395)span=.965;
        float gap=span*_Door.w*(1-top*.30);
        // The eastern rolled awning is raised intact, ties included.
        float cutoff=_Door.z>1.5?1.32:2.625;
        clip(max(abs(p.x)-gap,world.y-cutoff));
    }
    void sightLine(float2 pixel,float height){
        if(_Cutaway>0){
            float d=frac(52.982*frac(dot(floor(pixel),float2(.06711,.005837))));
            clip(d-_Cutaway*smoothstep(.64,1.12,height));
        }
    }
    ENDCG
    Pass {
        Tags {"LightMode"="ForwardBase"}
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
        sampler2D _MainTex, _BumpMap, _MetallicGlossMap;
        struct Varying {
            float4 pos:SV_POSITION;
            float2 uv:TEXCOORD0;
            float3 world:TEXCOORD1;
            half3 normal:TEXCOORD2;
            half3 tangent:TEXCOORD3;
            half3 binormal:TEXCOORD4;
            SHADOW_COORDS(5)
            UNITY_FOG_COORDS(6)
        };
        Varying vert(appdata_tan v){
            Varying o;
            raiseFlap(v.vertex);
            o.pos=UnityObjectToClipPos(v.vertex);
            o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
            o.normal=UnityObjectToWorldNormal(v.normal);
            o.tangent=UnityObjectToWorldDir(v.tangent.xyz);
            o.binormal=cross(o.normal,o.tangent)*(v.tangent.w*unity_WorldTransformParams.w);
            o.uv=v.texcoord.xy;
            TRANSFER_SHADOW(o);
            UNITY_TRANSFER_FOG(o,o.pos);
            return o;
        }
        half4 frag(Varying i,float side:VFACE):SV_Target {
            // One continuous Studio mesh. Leave the foot of the fabric visible
            // while the eye-line clears, without detaching the roof or furniture.
            partCurtain(i.world);
            sightLine(i.pos.xy,i.world.y);
            half3 base=tex2D(_MainTex,i.uv).rgb;
            half4 packed=tex2D(_MetallicGlossMap,i.uv);
            half metal=packed.r, gloss=packed.a;
            half3 detail=UnpackNormal(tex2D(_BumpMap,i.uv));
            float3 normal=i.tangent*detail.x+i.binormal*detail.y+i.normal*detail.z;
            float3 n=normalize(normal+float3(0,.00001,0))*sign(side);
            float3 l=normalize(_WorldSpaceLightPos0.xyz);
            float3 view=normalize(_WorldSpaceCameraPos-i.world);
            float3 h=normalize(view+l);
            half sun=SHADOW_ATTENUATION(i);
            half ndl=saturate(dot(n,l));
            half nv=saturate(dot(n,view));
            half3 sky=lerp(half3(.37,.36,.35),half3(.596,.64,.684),n.y*.5+.5);
            half3 ambient=max(sky,ShadeSH9(half4(n,1))*.74);
            half3 spec=lerp(half3(.046,.046,.046),base,metal);
            half sharp=exp2(3.2+4.6*gloss);
            half highlight=pow(saturate(dot(n,h)),sharp)*(.32+.95*gloss);
            half3 reflectance=spec+(1-spec)*pow(1-saturate(dot(h,view)),5);
            half3 key=_LightColor0.rgb*sun;
            half3 diffuse=base*(ambient+key*(.078+.68*ndl))*(1-.68*metal);
            half3 gleam=reflectance*key*highlight*ndl+spec*ambient*(.08+.35*gloss);
            half grazing=(1-metal)*pow(1-nv,4);
            half3 result=diffuse+gleam+base*(.048+.113*grazing);
            result*=lerp(.86,1,smoothstep(.6,1.12,i.world.y));
            if(_Door.w>0){
                float2 p=i.world.xz-_Door.xy;
                half shade=smoothstep(.68,1.22,p.y)*(1-smoothstep(1.12,1.77,abs(p.x)));
                shade*=(1-smoothstep(2.43,2.85,i.world.y))*(1-smoothstep(3.95,4.18,p.y));
                // Keep texture detail on the table in deep shade, without
                // exposing the sunlit colour of the back wall from the front.
                result=lerp(result,result*.27+half3(.048,.039,.031),shade*_Door.w);
            }
            UNITY_APPLY_FOG(i.fogCoord,result);
            return half4(result,1);
        }
        ENDCG
    }
    // Also render the canvas interior into the depth pass. Back-face culling
    // there would project distant buildings' screen shadows onto the tent.
    // Camera cutaways still keep the physical shadow on the field.
    Pass {
        Name "SHADOWCASTER"
        Tags {"LightMode"="ShadowCaster"}
        Cull Off
        ZWrite On
        ZTest LEqual
        CGPROGRAM
        #pragma target 3.5
        #pragma vertex shadowVert
        #pragma fragment shadowFrag
        #pragma multi_compile_shadowcaster
        #include "UnityCG.cginc"
        struct DepthVarying { V2F_SHADOW_CASTER; float3 world:TEXCOORD1; };
        DepthVarying shadowVert(appdata_base v){
            DepthVarying o;
            raiseFlap(v.vertex);
            o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
            TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
            return o;
        }
        float4 shadowFrag(DepthVarying i):SV_Target {
            // Match the perspective camera depth to its color pass.
            // The sun uses orthographic cascades and sees the full tent.
            partCurtain(i.world);
            if(abs(UNITY_MATRIX_P._m33)<.5)sightLine(i.pos.xy,i.world.y);
            SHADOW_CASTER_FRAGMENT(i)
        }
        ENDCG
    }
 }
 Fallback Off
}
