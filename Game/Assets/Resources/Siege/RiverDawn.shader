Shader "Fenghuo/RiverDawn" {
    Properties { _Mist("River mist", Color)=(.86,.716,.593,1) }
    SubShader {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off
        Pass {
            CGPROGRAM
            #pragma vertex skyVert
            #pragma fragment skyFrag
            #pragma target 3.0
            #include "UnityCG.cginc"
            struct interp { float4 clip:SV_POSITION; float3 ray:TEXCOORD0; };
            interp skyVert(float4 v:POSITION){
                interp o;o.clip=UnityObjectToClipPos(v);o.ray=v.xyz;return o;
            }
            float4 _Mist;
            float hash(float2 p){
                float3 r=frac(float3(p.xyx)*float3(.1031,.11369,.13787));
                r+=dot(r,r.yzx+19.19);
                return frac((r.x+r.y)*r.z);
            }
            float noise(float2 p){
                float2 i=floor(p),f=frac(p);
                f=f*f*(3-2*f);
                return lerp(lerp(hash(i),hash(i+float2(1,0)),f.x),lerp(hash(i+float2(0,1)),hash(i+1),f.x),f.y);
            }
            float textureBand(float2 p){
                return noise(p)*.49+noise(p*2.16+4)*.28+noise(p*4.1+13)*.15+noise(p*9.2)*.08;
            }
            float ridge(float2 flow){
                float base=textureBand(flow);
                float rock=1-abs(noise(flow*2.2)*2-1);
                return .74*base+.19*rock+.07*noise(flow*40.36);
            }
            half4 skyFrag(interp i):SV_Target{
                float3 v=normalize(i.ray);
                float y=v.y;
                float3 lightDir=normalize(float3(-.467,.078,1));
                float d=length(v-lightDir);
                float3 dawn=lerp(float3(.959,.77,.573),float3(.354,.443,.52),smoothstep(-.022,.6,y));
                // Project a slowly moving cloud deck along the view ray. The
                // horizon haze softens distant structure rather than drawing bands.
                float2 flow=v.xz*(3.6/max(.125,.27+y))+_Time.y*float2(.0068,-.003);
                float deck=textureBand(flow*.39);
                float clouds=textureBand(flow+deck*1.94+textureBand(flow*1.43)*.61);
                float billow=textureBand(flow*2.1+1.42*clouds);
                float haze=saturate((clouds-.47)*2.7+(deck-.33)*1.54+(billow-.46)*.69);
                float3 overcast=lerp(float3(.893,.778,.659),float3(.372,.374,.396),saturate(.13+haze*.41-.16*billow+.39*y));
                dawn=lerp(dawn,overcast,smoothstep(.02,.86,haze)*.94);
                dawn+=float3(.249,.193,.146)*exp(-4.7*d);
                dawn+=float3(.12,.178,.181)*(1-smoothstep(.021,.023,d))*(1-haze*.68);
                float2 az=v.xz;
                [unroll]for(int k=0;k<3;k++){
                    float2 p=az*(8.6+5.8*k)+float2(k*8.29,9.08);
                    float profile=ridge(p);
                    float high=.016+.152*profile-.021*k-.034*exp(-16*d);
                    float fog=1-smoothstep(.003,.063,high-y);
                    float shade=textureBand(p*float2(2,2.25)+float2(14,8)*y);
                    float3 rock=lerp(float3(.643,.531,.512),float3(.286,.336,.374),k*.48);
                    rock+=(shade-.44)*float3(.27,.21,.181);
                    rock=lerp(rock,_Mist.rgb,.26+fog*.29+.11*clouds);
                    dawn=lerp(dawn,rock,smoothstep(-.0015,.0015,high-y));
                }
                dawn=lerp(_Mist.rgb,dawn,smoothstep(-.016,.067,y));
                return half4(dawn,1);
            }
            ENDCG
        }
    }
    Fallback Off
}
