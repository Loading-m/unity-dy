Shader "Fenghuo/FactionPBR"
{
    Properties
    {
        _Color ("基础色调 (Base Color)", Color) = (1, 1, 1, 1)
        _MainTex ("基础颜色贴图 (Albedo)", 2D) = "white" {}
        [Normal] _BumpMap ("切线空间法线 (Normal Map)", 2D) = "bump" {}
        _BumpScale ("法线凹凸强度", Range(0, 2.5)) = 1.0
        _MetallicGlossMap ("金属度(R)光滑度(A)贴图", 2D) = "black" {}
        _HasMetallicMap ("启用金属光滑贴图", Float) = 0.0
        _Metallic ("金属度 (Metallic)", Range(0, 1)) = 0.25
        _Glossiness ("光滑度 (Smoothness)", Range(0, 1)) = 0.52

        [Header(Smart Faction Tinting)]
        _Team ("阵营军装主色 (齐青/楚红/燕蓝/赵金)", Color) = (0.021, 0.54, 0.47, 1)
        [Enum(External,0,Blade,1,Pike,2,Bow,3,Marshal,4,Saddle,5)] _SilkRegion ("阵营布面", Float) = 0
        _FactionTintStrength ("智能阵营染色强度", Range(0, 1)) = 0.85

        [Header(GPU Vertex Animation Texture)]
        [HideInInspector] _FieldGear ("Equipment",Float)=0
        [HideInInspector] _Withdraw ("Departure",Float)=0
        [Toggle] _UseVAT ("启用军团 VAT 顶点骨骼动画", Float) = 0.0
        _VatPos ("VAT 顶点位置贴图 (RGBAHalf)", 2D) = "black" {}
        _VatNorm ("VAT 顶点法线贴图", 2D) = "bump" {}
        [HideInInspector] _VatOctNormals ("Octahedral RG normals",Float)=0
        _VatParams ("VAT 贴图参数 (宽,高,每帧行数,总帧数)", Vector) = (1, 1, 1, 1)
        _VatIdle ("Idle (起始帧,帧数,FPS,时长)", Vector) = (0, 1, 30, 1)
        _VatRun ("Run (起始帧,帧数,FPS,时长)", Vector) = (0, 1, 30, 1)
        _VatAttack ("Attack (起始帧,帧数,FPS,时长)", Vector) = (0, 1, 30, 1)
        _VatRam ("抬木", Vector) = (0, 1, 30, 1)
        _VatHold ("顶门", Vector) = (0, 1, 30, 1)
        _VatArts ("兵器招式", Vector) = (0, 0, 0, 0)
        _VatSalute ("插旗庆捷 (起始帧,帧数,FPS,时长)", Vector) = (0, 0, 0, 0)
        _VatTravel ("慢步、后撤、左移、右移", Vector) = (0, 0, 0, 0)
        _VatGuard ("抬盾 (起始帧,帧数)", Vector) = (0, 0, 0, 0)
        _VatImpact ("受击 (起始帧,帧数,方向数,时长)", Vector) = (0, 0, 0, 0)
        _VatDeath ("Death (起始帧,帧数,FPS,时长)", Vector) = (0, 1, 30, 1)
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 300

        CGINCLUDE
        #include "UnityCG.cginc"

        UNITY_INSTANCING_BUFFER_START(Units)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Motion)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Combat)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Stride)
        UNITY_INSTANCING_BUFFER_END(Units)

        float _UseVAT, _FieldGear, _Withdraw;
        float WithdrawAmount(float4 m) {
            // Negative values gently dull the glint of resting gear. Positive
            // values use identical coverage in the colour and shadow passes.
            if (_UseVAT < .5) return _FieldGear>1.5 ? -1 : saturate(_Withdraw);
            if (m.w <= 1.5 || m.w >= 2.5) return 0;
            if (_FieldGear < .5) return smoothstep(.18,.62,m.z);
            if (m.y < -.5) return 1; // empty-handed platform operator
            return _FieldGear>1.5 ? -smoothstep(.64,.93,m.z) : 0;
        }
        void Depart(float2 pixel, float amount) {
            if (amount > 0) {
                float grain = frac(52.982*frac(dot(floor(pixel),float2(.06711056,.00583715))));
                clip(grain-amount);
            }
        }
        sampler2D _VatPos;
        sampler2D _VatNorm;
        float _VatOctNormals;
        float3 UnpackVatNormal(float2 rg) {
            float2 xy = rg*2.0-1.0;
            float3 n = float3(xy,1.0-abs(xy.x)-abs(xy.y));
            n.xy -= sign(xy)*saturate(-n.z);
            return normalize(n);
        }
        float4 _VatParams;
        float4 _VatIdle;
        float4 _VatRun;
        float4 _VatAttack, _VatArts, _VatSalute;
        float4 AttackClip(float form)
        {
            float4 info=_VatAttack;
            if (form>0.5 && form<=_VatArts.z) {
                info.x=_VatArts.x+(form-1.)*_VatArts.y;
                info.y=_VatArts.y;
            }
            return info;
        }
        float4 _VatDeath, _VatRam, _VatHold, _VatImpact, _VatGuard, _VatTravel;
        float _BattleTime;

        void SampleVatClip(float4 uv2, float4 clipInfo, float normTime, bool loopClip, out float3 outPos, out float3 outNorm)
        {
            float startFrame = clipInfo.x;
            float frameCount = max(1.0, clipInfo.y);
            float texHeight = max(1.0, _VatParams.y);
            float rowsPerFrame = max(1.0, _VatParams.z);
            float rowInFrame = floor(uv2.y + 0.25);

            float localFrame = loopClip
                ? frac(normTime) * frameCount
                : saturate(normTime) * max(0.0, frameCount - 1.0);

            float f0 = floor(localFrame);
            float fracF = localFrame - f0;
            float f1 = loopClip
                ? ((f0 + 1.0 >= frameCount - 0.01) ? 0.0 : (f0 + 1.0))
                : min(frameCount - 1.0, f0 + 1.0);

            float row0 = (startFrame + f0) * rowsPerFrame + rowInFrame;
            float row1 = (startFrame + f1) * rowsPerFrame + rowInFrame;

            float v0 = (row0 + 0.5) / texHeight;
            float v1 = (row1 + 0.5) / texHeight;

            float3 p0 = tex2Dlod(_VatPos, float4(uv2.x, v0, 0.0, 0.0)).xyz;
            float3 p1 = tex2Dlod(_VatPos, float4(uv2.x, v1, 0.0, 0.0)).xyz;
            outPos = lerp(p0, p1, fracF);

            // UV2.zw addresses independent normal tracks across hard edges.
            // Existing unsplit baked meshes provide only UV2.xy.
            float2 normalUV = _VatOctNormals > 1.5 ? uv2.zw : uv2.xy;
            float normalOffset = floor(normalUV.y + 0.25) - rowInFrame;
            float vn0 = (row0 + normalOffset + 0.5) / texHeight;
            float vn1 = (row1 + normalOffset + 0.5) / texHeight;
            float3 n0 = tex2Dlod(_VatNorm, float4(normalUV.x, vn0, 0.0, 0.0)).xyz;
            float3 n1 = tex2Dlod(_VatNorm, float4(normalUV.x, vn1, 0.0, 0.0)).xyz;
            // Decode each frame before interpolating across an octahedron seam.
            if (_VatOctNormals > .5) {
                n0 = UnpackVatNormal(n0.xy);
                n1 = UnpackVatNormal(n1.xy);
            }
            outNorm = normalize(lerp(n0, n1, fracF) + float3(0.0, 1e-5, 0.0));
        }

        // Select at most two directional takes plus the walk/run crossfade.
        // All are rig samples, including quiver, bowstring and both grips.
        void SampleStride(float4 uv, float4 step, out float3 p, out float3 n)
        {
            float flank=saturate(abs(step.y));
            float reverse=clamp(step.z,0.,1.-flank);
            float front=max(0.,1.-flank-reverse);
            float run=front*saturate(step.x);
            float walk=front-run;
            float3 v,normal;
            p=0.; n=0.;
            float4 clipInfo=_VatTravel;
            UNITY_BRANCH if(walk>.001){
                SampleVatClip(uv,clipInfo,step.w,true,v,normal);
                p+=v*walk;n+=normal*walk;
            }
            UNITY_BRANCH if(run>.001){
                SampleVatClip(uv,_VatRun,step.w,true,v,normal);
                p+=v*run;n+=normal*run;
            }
            UNITY_BRANCH if(reverse>.001){
                clipInfo.x=_VatTravel.x+_VatTravel.y;
                SampleVatClip(uv,clipInfo,step.w,true,v,normal);
                p+=v*reverse;n+=normal*reverse;
            }
            UNITY_BRANCH if(flank>.001){
                clipInfo.x=_VatTravel.x+(step.y<0.?2.:3.)*_VatTravel.y;
                SampleVatClip(uv,clipInfo,step.w,true,v,normal);
                p+=v*flank;n+=normal*flank;
            }
            n=normalize(n+float3(0.,1e-5,0.));
        }

        // Calibrated from the actual rigid kit meshes. The final X coordinate
        // splits the separate pieces even before the released weapon settles.
        void RestKit(float finalX, float amount, inout float3 p, inout float3 n) {
            float2 fit;
            if (_FieldGear < 2.5) // shield or blade
                fit=finalX<0 ? float2(0,-.046) : float2(.053,-.04467);
            else if (_FieldGear < 3.5)
                fit=float2(-.031,.01956); // pike rests on butt and tassel
            else {
                // Model-space quiver offset, in Qi / Chu / Yan / Zhao order.
                float baseY=_FieldGear<4.5?-.08181:_FieldGear<5.5?-.06737:_FieldGear<6.5?-.07696:-.06650;
                fit=finalX<-.28 ? float2(.196,-.22239) : float2(.255,baseY);
            }
            float s=amount*fit.x, c=sqrt(1-s*s);
            p.yz=c*p.yz+s*float2(-p.z,p.y)+float2(amount*fit.y,0);
            n.yz=c*n.yz+s*float2(-n.z,n.y);
        }

        void EvaluateVatVertex(float4 uv2, float4 motion, inout float3 posOS, inout float3 normOS)
        {
            if (_UseVAT < 0.5) {
                if (_FieldGear>1.5) RestKit(posOS.x,1,posOS,normOS);
                return;
            }

            float phase = motion.x;
            float move = saturate(motion.y);
            float progress = saturate(motion.z);
            float state = motion.w;

            float clockTime = abs(_BattleTime) > 0.0001 ? _BattleTime : _Time.y;
            // Victory is a one-shot from the flag clock, never the wall crew
            // or an attack. Older/custom atlases stay at rest until rebaked.
            UNITY_BRANCH if (state > 5.5 && state < 6.5)
            {
                if (_VatSalute.y > 1.0 && _VatSalute.x + _VatSalute.y <= _VatParams.w)
                    SampleVatClip(uv2, _VatSalute, progress, false, posOS, normOS);
                else
                    SampleVatClip(uv2, _VatIdle, 0.0, false, posOS, normOS);
                return;
            }
            // A planted catch step followed by a muted dissolve. The body
            // never samples the ground take, including during zoom or pause.
            UNITY_BRANCH if (state > 1.5 && state < 2.5) {
                bool gear=_FieldGear>.5;
                if (!gear || progress<.36) {
                    float phaseStep=1-saturate(progress/.36);
                    float t=.50*(1-phaseStep*sqrt(phaseStep))
                            +.06*smoothstep(.27,.58,progress);
                    SampleVatClip(uv2,_VatImpact.y>1.0 ? _VatImpact : _VatIdle,t,false,posOS,normOS);
                    float4 interrupted=UNITY_ACCESS_INSTANCED_PROP(Units,_Combat);
                    UNITY_BRANCH if (progress<.065 && interrupted.x>0) {
                        float3 prior=posOS,priorN=normOS;
                        float w=1-smoothstep(0,.065,progress);
                        if (motion.y<-.5) {
                            SampleVatClip(uv2,_VatRam,clockTime/max(.1,_VatRam.w)*.4+phase*.15915494,true,prior,priorN);
                        } else if (interrupted.w>=0) {
                            float form=floor(interrupted.w*.5);
                            float hit=interrupted.w-2*form;
                            SampleVatClip(uv2,AttackClip(form),hit,false,prior,priorN);
                            w*=smoothstep(0,.08,hit)*(1-smoothstep(.92,1,hit));
                        } else if (move>.001 && _VatTravel.z>=4.) {
                            SampleStride(uv2,UNITY_ACCESS_INSTANCED_PROP(Units,_Stride),prior,priorN);
                            w*=move;
                        } else w=0;
                        if(w>0){
                            posOS=lerp(posOS,prior,w);
                            normOS=normalize(lerp(normOS,priorN,w)+float3(0,1e-5,0));
                        }
                    }
                    if (!gear || progress<=.19) return;
                }
                // First match the hand exactly, then let the separate kit take
                // its authored path. An unarmed crew member has no kit at all.
                float3 piece,pieceN;
                // Tip into free fall while the last of the uniform fades.
                // Return to the authored clock by the 0.69 landing cue.
                float at=progress+.116*smoothstep(.18,.38,progress)*(1-smoothstep(.46,.775,progress));
                SampleVatClip(uv2,_VatDeath,at,false,piece,pieceN);
                if(progress<.36){
                    float release=smoothstep(.19,.36,progress);
                    posOS=lerp(posOS,piece,release);
                    normOS=normalize(lerp(normOS,pieceN,release)+float3(0,1e-5,0));
                }else{
                    posOS=piece;normOS=pieceN;
                    if (_FieldGear>1.5 && at>.40) {
                        float row=(_VatDeath.x+_VatDeath.y-1)*_VatParams.z+floor(uv2.y+.25);
                        float x=tex2Dlod(_VatPos,float4(uv2.x,(row+.5)/_VatParams.y,0,0)).x;
                        RestKit(x,smoothstep(.40,.77,at),posOS,normOS);
                    }
                }
                return;
            }
            float phaseNorm = phase * 0.15915494;

            float idleDur = max(0.05, _VatIdle.w);
            float runDur = max(0.05, _VatRun.w);

            float3 pLoco=posOS, nLoco=normOS;
            UNITY_BRANCH if(state<2.5){
                UNITY_BRANCH if(move<.999)
                    SampleVatClip(uv2, _VatIdle, clockTime / idleDur + phaseNorm, true, pLoco, nLoco);
                UNITY_BRANCH if(move>.001){
                    float3 pRun,nRun;
                    UNITY_BRANCH if(_VatTravel.z>=4. && (state<-.5 || (state>.5 && state<1.5))){
                        float4 step=UNITY_ACCESS_INSTANCED_PROP(Units,_Stride);
                        SampleStride(uv2,step,pRun,nRun);
                    }else{
                        float phaseRun=state<-.5?motion.z:clockTime/runDur+phaseNorm;
                        SampleVatClip(uv2,_VatRun,phaseRun,true,pRun,nRun);
                    }
                    float w=move>.999?1.:move;
                    pLoco=lerp(pLoco,pRun,w);
                    nLoco=normalize(lerp(nLoco,nRun,w)+float3(0.,1e-5,0.));
                }
            }

            if (state > 4.5)
            {
                // Both clips are empty-handed takes from this same rig. The
                // release progresses from a low two-hand lift to a full press.
                float3 pLift,nLift,pTip,nTip;
                float operating = saturate(motion.y);
                SampleVatClip(uv2,_VatRam,clockTime/max(.1,_VatRam.w)*.4+phaseNorm,true,pLift,nLift);
                SampleVatClip(uv2,_VatHold,.1+operating*.82,false,pTip,nTip);
                float w=operating*(1-saturate(motion.z));
                posOS=lerp(pLift,pTip,w);
                normOS=normalize(lerp(nLift,nTip,w)+float3(0,1e-5,0));
            }
            else if (state > 2.5)
            {
                float4 gate = state > 3.5 ? _VatHold : _VatRam;
                SampleVatClip(uv2, gate, clockTime / max(.1, gate.w) + phaseNorm, true, posOS, normOS);
            }
            else if (state > 0.5)
            {
                float3 pAtk, nAtk;
                SampleVatClip(uv2, AttackClip(round((state-1.)*10.)), progress, false, pAtk, nAtk);
                float wAtk = smoothstep(0.0, 0.08, progress) * (1.0 - smoothstep(0.92, 1.0, progress));
                posOS = lerp(pLoco, pAtk, wAtk);
                normOS = normalize(lerp(nLoco, nAtk, wAtk) + float3(0.0, 1e-5, 0.0));
            }
            else
            {
                posOS = pLoco;
                normOS = nLoco;
                // A negative strength raises the shield, a positive one reacts
                // to damage. Body, weapon and shadow sample the very same take.
                float4 hit = UNITY_ACCESS_INSTANCED_PROP(Units, _Combat);
                UNITY_BRANCH if (state < -0.5 && hit.x < 0.0 && _VatGuard.y > 1.0)
                {
                    float3 guardPosition,guardNormal;
                    float g=saturate(-hit.x);
                    SampleVatClip(uv2, _VatGuard, g, false, guardPosition, guardNormal);
                    float plant=smoothstep(0.0,0.41,g);
                    posOS=lerp(posOS,guardPosition,plant);
                    normOS=normalize(lerp(normOS,guardNormal,plant)+float3(0,1e-5,0));
                }
                UNITY_BRANCH if (state < -0.5 && hit.x > 0.0 && _VatImpact.z >= 1.0)
                {
                    float t = saturate(hit.y);
                    float4 take = _VatImpact;
                    take.x += clamp(hit.z, 0.0, take.z - 1.0) * take.y;
                    float3 impactPosition, impactNormal;
                    SampleVatClip(uv2, take, t, false, impactPosition, impactNormal);
                    // Begin on the interrupted cut / draw, then catch the step
                    // and release smoothly into the current walking phase.
                    UNITY_BRANCH if (hit.w >= 0.0 && t < 0.20)
                    {
                        float3 previous, previousN;
                        float interrupted=floor(hit.w*.5);
                        float at=hit.w-2.*interrupted;
                        SampleVatClip(uv2, AttackClip(interrupted), at, false, previous, previousN);
                        float w = smoothstep(0.0, 0.08, at) * (1.0 - smoothstep(0.92, 1.0, at))
                            * (1.0 - smoothstep(0.0, 0.20, t));
                        posOS = lerp(posOS, previous, w);
                        normOS = lerp(normOS, previousN, w);
                    }
                    float weight = saturate(hit.x) * smoothstep(0.0, 0.13, t) * (1.0 - smoothstep(0.60, 0.82, t));
                    posOS = lerp(posOS, impactPosition, weight);
                    normOS = normalize(lerp(normOS, impactNormal, weight) + float3(0.0, 1e-5, 0.0));
                }
            }
        }
        ENDCG

        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="ForwardBase" }
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_fwdbase nolightmap nodynlightmap nodirlightmap novertexlight
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

            #include "UnityStandardUtils.cginc"
            #include "Lighting.cginc"
            #include "AutoLight.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            sampler2D _BumpMap;
            sampler2D _MetallicGlossMap;
            float _BumpScale;
            float _HasMetallicMap;
            float _Metallic;
            float _Glossiness;
            float4 _Color;
            float4 _Team;
            float _FactionTintStrength;
            // xz threshold and opening amount for the three live tents.
            // Renderers that share this material need no per-unit clones.
            float4 _CampDoorShade[3];

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 uv : TEXCOORD0;
                float4 uv2 : TEXCOORD1;
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
                float3 tspace0 : TEXCOORD2;
                float3 tspace1 : TEXCOORD3;
                float3 tspace2 : TEXCOORD4;
                SHADOW_COORDS(5)
                UNITY_FOG_COORDS(6)
                float retreat:TEXCOORD7;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float3 RgbToHsv(float3 c)
            {
                float4 K = float4(0.0, -1.0 / 3.0, 2.0 / 3.0, -1.0);
                float4 p = lerp(float4(c.bg, K.wz), float4(c.gb, K.xy), step(c.b, c.g));
                float4 q = lerp(float4(p.xyw, c.r), float4(c.r, p.yzx), step(p.x, c.r));
                float d = q.x - min(q.w, q.y);
                float e = 1.0e-6;
                return float3(abs(q.z + (q.w - q.y) / (6.0 * d + e)), d / (q.x + e), q.x);
            }

            float HueDist(float h1, float h2)
            {
                float d = abs(h1 - h2);
                return min(d, 1.0 - d);
            }

            #include "FieldSilk.cginc"

            float3 ApplySmartFactionTint(float3 albedo, float metallic, float4 teamColor, float strength)
            {
                if (_SilkRegion < -.5 || strength <= 0) return albedo;
                if (_SilkRegion > 0.5) return FieldSilk(albedo, metallic, teamColor.rgb, strength);
                float3 hsv = RgbToHsv(albedo);
                float hue = hsv.x;
                float sat = hsv.y;
                float val = hsv.z;

                // 1. Preserve high-metallic iron/steel/bronze plates & dark hair/boots
                float metalMask = smoothstep(0.32, 0.68, metallic);
                float darkMask = 1.0 - smoothstep(0.08, 0.22, val);

                // Also preserve neutral mid-grey steel scale armor when no explicit metallic map is bound
                float neutralSteelMask = (1.0 - smoothstep(0.06, 0.15, sat)) *
                                         smoothstep(0.16, 0.24, val) *
                                         (1.0 - smoothstep(0.44, 0.60, val));

                // 2. Preserve warm gold ornaments & gilt trim (hue ~ 36-54 deg => 0.10-0.15)
                float goldMask = (1.0 - smoothstep(0.032, 0.072, HueDist(hue, 0.118))) *
                                 smoothstep(0.28, 0.52, sat) *
                                 smoothstep(0.28, 0.52, val);

                // 3. Preserve human skin regions (hue ~ 12-34 deg => 0.033-0.095, moderate saturation)
                float skinMask = (1.0 - smoothstep(0.026, 0.058, HueDist(hue, 0.058))) *
                                 smoothstep(0.12, 0.24, sat) *
                                 (1.0 - smoothstep(0.55, 0.78, sat)) *
                                 smoothstep(0.30, 0.48, val) *
                                 (1.0 - metalMask);

                float preserve = saturate(max(max(metalMask, darkMask), max(neutralSteelMask * 0.85, max(goldMask, skinMask))));
                // Retain silver hair, eyes, ivory and the neutral edges of metal.
                float dyeMask = (1.0 - preserve) * saturate(strength) * smoothstep(.09,.27,sat);

                // Preserve woven cloth shading, embroidery contrast, and ambient occlusion
                float lum = dot(albedo, float3(0.2126, 0.7152, 0.0722));
                float3 dyedCloth = saturate(teamColor.rgb * (lum * 1.32 + 0.045) + albedo * 0.16);
                return lerp(albedo, dyedCloth, dyeMask);
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 posOS = v.vertex.xyz;
                float3 normOS = normalize(v.normal + float3(0.0, 1e-5, 0.0));
                float4 motion = UNITY_ACCESS_INSTANCED_PROP(Units, _Motion);

                EvaluateVatVertex(v.uv2, motion, posOS, normOS);
                o.retreat=WithdrawAmount(motion);

                float4 worldPos4 = mul(unity_ObjectToWorld, float4(posOS, 1.0));
                o.worldPos = worldPos4.xyz;
                o.pos = mul(UNITY_MATRIX_VP, worldPos4);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);

                float3 worldNormal = UnityObjectToWorldNormal(normOS);
                float3 tangentOS = length(v.tangent.xyz) > 0.01 ? v.tangent.xyz : float3(1.0, 0.0, 0.0);
                // Orthonormalize tangent against animated VAT normal
                tangentOS = normalize(tangentOS - normOS * dot(tangentOS, normOS) + float3(1e-5, 0.0, 0.0));
                float3 worldTangent = UnityObjectToWorldDir(tangentOS);
                float tangentSign = (abs(v.tangent.w) > 0.01 ? v.tangent.w : 1.0) * unity_WorldTransformParams.w;
                float3 worldBitangent = cross(worldNormal, worldTangent) * tangentSign;

                o.tspace0 = float3(worldTangent.x, worldBitangent.x, worldNormal.x);
                o.tspace1 = float3(worldTangent.y, worldBitangent.y, worldNormal.y);
                o.tspace2 = float3(worldTangent.z, worldBitangent.z, worldNormal.z);

                // Transfer shadow using animated object-space vertex
                v.vertex.xyz = posOS;
                TRANSFER_SHADOW(o);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 frag(v2f i, float facing : VFACE) : SV_Target
            {
                Depart(i.pos.xy,i.retreat);
                float4 baseSample = tex2D(_MainTex, i.uv) * _Color;

                float metallic = _Metallic;
                float smoothness = _Glossiness;
                if (_HasMetallicMap > 0.5)
                {
                    float4 mg = tex2D(_MetallicGlossMap, i.uv);
                    metallic = saturate(mg.r * _Metallic * 2.0);
                    smoothness = saturate(mg.a * _Glossiness * 1.5);
                }

                float3 albedo = ApplySmartFactionTint(baseSample.rgb, metallic, _Team, _FactionTintStrength);

                float3 tnormal = UnpackScaleNormal(tex2D(_BumpMap, i.uv), _BumpScale);
                float3 n = normalize(float3(
                    dot(i.tspace0, tnormal),
                    dot(i.tspace1, tnormal),
                    dot(i.tspace2, tnormal)
                )) * (facing >= 0.0 ? 1.0 : -1.0);

                float3 v = normalize(_WorldSpaceCameraPos.xyz - i.worldPos);
                float3 l = normalize(_WorldSpaceLightPos0.xyz);
                float3 h = normalize(v + l);

                float shadow = SHADOW_ATTENUATION(i);
                float ndl = saturate(dot(n, l));
                float ndv = saturate(dot(n, v));
                float ndh = saturate(dot(n, h));

                // Physically-inspired GGX/Blinn-Phong hybrid matching Fenghuo battlefield lighting
                float3 dielecSpec = float3(0.04, 0.04, 0.04);
                float3 specColor = lerp(dielecSpec, albedo, metallic);
                float oneMinusReflectivity = (1.0 - metallic) * 0.96;
                float3 diffColor = albedo * oneMinusReflectivity;

                float3 ambient = ShadeSH9(float4(n, 1.0));
                ambient = max(ambient, float3(0.28, 0.32, 0.41) + float3(0.20, 0.19, 0.16) * (n.y * 0.5 + 0.5));

                float specPow = exp2(10.0 * smoothness + 1.0);
                float specNorm = (specPow + 8.0) * 0.03978873;
                float specTerm = pow(ndh, specPow) * specNorm * smoothness;

                float fresnel = pow(1.0 - ndv, 4.0);
                float3 fresnelSpec = lerp(specColor, saturate(specColor + smoothness), fresnel);

                float3 directDiffuse = diffColor * _LightColor0.rgb * (ndl * 0.88 + 0.08) * shadow;
                float3 directSpec = fresnelSpec * _LightColor0.rgb * (specTerm * ndl * shadow);
                float3 indirectSpec = specColor * ambient * (0.25 + 0.75 * smoothness) * (0.4 + 0.6 * fresnel);
                float3 heroRim = pow(1.0 - ndv, 3.2) * (0.06 + 0.28 * metallic) * float3(1.0, 0.79, 0.48);

                // Warm gate lantern bounce matching Patina.shader battlefield atmosphere
                float3 lantern = float3(0.0, 0.0, 0.0);
                if (i.worldPos.z > 13.12 && i.worldPos.z < 19.0 && abs(i.worldPos.x) < 5.8 && i.worldPos.y < 6.4)
                {
                    float3 lamp = float3(4.17 - abs(i.worldPos.x), 3.31 - i.worldPos.y, 15.37 - i.worldPos.z);
                    lantern = albedo * float3(1.0, 0.69, 0.33) * (1.25 / (1.0 + 0.18 * dot(lamp, lamp)));
                }

                float3 finalColor = diffColor * ambient + directDiffuse + directSpec + indirectSpec + heroRim + lantern;
                // Let the front edge of a shield catch daylight before its
                // bearer as he emerges. Inactive doors leave colour unchanged.
                if(i.worldPos.z>41 && i.worldPos.z<45.4 && i.worldPos.y<2.92){
                    int gate=i.worldPos.x < -7 ? 1 : (i.worldPos.x > 7 ? 2 : 0);
                    float4 door=_CampDoorShade[gate];
                    float2 p=i.worldPos.xz-door.xy;
                    half interior=smoothstep(-.40,.68,p.y)*(1-smoothstep(1.12,1.65,p.y));
                    half shade=door.w*interior*(1-smoothstep(.66,1.06,abs(p.x)));
                    finalColor*=1.0-.75*shade;
                }
                if(i.retreat<0) {
                    float dull=dot(finalColor,float3(.24,.65,.11));
                    finalColor=lerp(finalColor,min(dull,.56)*float3(.92,.83,.73),-.46*i.retreat);
                }
                if(i.retreat>0)finalColor=lerp(finalColor,float3(1.1,.65,.21),.55*sin(i.retreat*3.14159));
                UNITY_APPLY_FOG(i.fogCoord, finalColor);
                return half4(finalColor, 1.0);
            }
            ENDCG
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            Cull Off

            CGPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma target 3.5
            #pragma multi_compile_shadowcaster
            #pragma multi_compile_instancing

            struct appdata_shadow
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 uv2 : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f_shadow
            {
                V2F_SHADOW_CASTER;
                float retreat:TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f_shadow vertShadow(appdata_shadow v)
            {
                v2f_shadow o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f_shadow, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 posOS = v.vertex.xyz;
                float3 normOS = normalize(v.normal + float3(0.0, 1e-5, 0.0));
                float4 motion = UNITY_ACCESS_INSTANCED_PROP(Units, _Motion);

                EvaluateVatVertex(v.uv2, motion, posOS, normOS);
                o.retreat=WithdrawAmount(motion);

                v.vertex.xyz = posOS;
                v.normal = normOS;
                TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
                return o;
            }

            float4 fragShadow(v2f_shadow i) : SV_Target
            {
                Depart(i.pos.xy,i.retreat);
                SHADOW_CASTER_FRAGMENT(i)
            }
            ENDCG
        }
    }
    Fallback "Diffuse"
}
