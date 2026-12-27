Shader "Fenghuo/WarhorseCoat"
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

        [Enum(Original,0,Frost,1,DarkBay,2)] _Coat ("主将坐骑毛色", Float) = 0
        [HideInInspector] _UseVAT ("", Float) = 0
        [HideInInspector] _Withdraw ("Departure", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 300

        // Match FactionPBR's forward lighting on the original armour and leather.
        // The mounted model has real bones and carries its rest shape in UV3.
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

            #include "UnityCG.cginc"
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
            float _Coat;
            float _Withdraw;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 uv : TEXCOORD0;
                float3 rest : TEXCOORD2;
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
                float3 rest : TEXCOORD7;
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

            #include "../../Shaders/FieldSilk.cginc"

            float3 ApplySmartFactionTint(float3 albedo, float metallic, float4 teamColor, float strength)
            {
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

            // Work in the atlas's perceptual colour space. Reddish chroma is
            // shared by bay hair and saddle leather; neither cue alone is safe.
            float3 PaintedCoat(float3 source, float3 equipment, float3 rest)
            {
                #ifndef UNITY_COLORSPACE_GAMMA
                    source = LinearToGammaSpace(source);
                #endif
                float red = source.r;
                float span = max(0.001, red - source.b);
                float warmth = (source.g - source.b) / span;
                float chestnut = smoothstep(.042,.113,span) * smoothstep(.135,.245,red)
                                * smoothstep(.225,.41,span / max(.01,red))
                                * smoothstep(.015,.125,warmth) * (1.0 - smoothstep(.355,.47,warmth));

                // Metres in WarhorseSeat rest space. Protect the saddle and its
                // skirts, hanging stirrup straps, hoof walls and soft muzzle.
                float x = abs(rest.x);
                float y = rest.y;
                float z = rest.z;
                float seat = smoothstep(-.455,-.35,z) * (1.0 - smoothstep(.36,.485,z))
                             * smoothstep(1.04,1.18,y);
                float strap = (1.0 - smoothstep(.095,.16,abs(z-.166)))
                              * smoothstep(.23,.295,x) * smoothstep(.82,.93,y);
                float nose = smoothstep(1.225,1.335,z) * (1.0 - smoothstep(1.79,1.92,y));
                float eye = 1.0 - smoothstep(.029,.078,length(rest.yz - float2(2.105,1.19)));
                float bare = (1.0 - max(max(seat,strap),max(nose,eye))) * smoothstep(.080,.188,y);

                // Preserve highlights and occlusion from the original coat.
                float value = dot(source,float3(.54,.35,.11));
                float shade = saturate((value-.095)*1.83);
                float grey = .095 + .86*shade*(1.68-.68*shade);
                float3 frost = grey * lerp(float3(.78,.865,.955),float3(1.02,1.00,.968),
                                           smoothstep(.165,.54,value));
                float3 bay = value * (.235+.405*value) * lerp(float3(.83,.87,1.0),
                             float3(1.26,.745,.62),smoothstep(.20,.55,value));
                float3 hair = _Coat < 1.5 ? frost : bay;
                #ifndef UNITY_COLORSPACE_GAMMA
                    hair = GammaToLinearSpace(hair);
                #endif
                return lerp(equipment,hair,chestnut * bare * step(.5,_Coat));
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 posOS = v.vertex.xyz;
                float3 normOS = normalize(v.normal + float3(0.0, 1e-5, 0.0));
                o.rest = v.rest;

                float4 worldPos4 = mul(unity_ObjectToWorld, float4(posOS, 1.0));
                o.worldPos = worldPos4.xyz;
                o.pos = mul(UNITY_MATRIX_VP, worldPos4);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);

                float3 worldNormal = UnityObjectToWorldNormal(normOS);
                float3 tangentOS = length(v.tangent.xyz) > 0.01 ? v.tangent.xyz : float3(1.0, 0.0, 0.0);
                // Orthonormalize tangent against the skinned normal
                tangentOS = normalize(tangentOS - normOS * dot(tangentOS, normOS) + float3(1e-5, 0.0, 0.0));
                float3 worldTangent = UnityObjectToWorldDir(tangentOS);
                float tangentSign = (abs(v.tangent.w) > 0.01 ? v.tangent.w : 1.0) * unity_WorldTransformParams.w;
                float3 worldBitangent = cross(worldNormal, worldTangent) * tangentSign;

                o.tspace0 = float3(worldTangent.x, worldBitangent.x, worldNormal.x);
                o.tspace1 = float3(worldTangent.y, worldBitangent.y, worldNormal.y);
                o.tspace2 = float3(worldTangent.z, worldBitangent.z, worldNormal.z);

                // Transfer shadow using the skinned object-space vertex
                v.vertex.xyz = posOS;
                TRANSFER_SHADOW(o);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 frag(v2f i, float facing : VFACE) : SV_Target
            {
                // Match the reused FactionPBR shadow pass and the unpainted horse.
                if (_Withdraw > 0) {
                    float grain = frac(52.982*frac(dot(floor(i.pos.xy),float2(.06711056,.00583715))));
                    clip(grain - _Withdraw);
                }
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
                albedo = PaintedCoat(baseSample.rgb, albedo, i.rest);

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
                UNITY_APPLY_FOG(i.fogCoord, finalColor);
                return half4(finalColor, 1.0);
            }
            ENDCG
        }

        UsePass "Fenghuo/FactionPBR/SHADOWCASTER"
    }
    Fallback Off
}
