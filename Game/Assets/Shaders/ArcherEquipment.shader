Shader "Fenghuo/ArcherEquipment"
{
    Properties
    {
        _MainTex ("角片、漆木和皮革", 2D) = "white" {}
        _MetallicGlossMap ("金属度 R · 光滑度 A", 2D) = "black" {}
        [HideInInspector] _Gear ("Part", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma target 3.5
        #pragma surface surf Standard vertex:vert addshadow fullforwardshadows
        #pragma multi_compile_instancing
        #include "UnityCG.cginc"
        sampler2D _MainTex, _MetallicGlossMap;
        float _Gear;
        UNITY_INSTANCING_BUFFER_START(Archer)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Tension)
        UNITY_INSTANCING_BUFFER_END(Archer)
        struct Input {float2 uv_MainTex;};

        void vert(inout appdata_full v) {
            UNITY_SETUP_INSTANCE_ID(v);
            if (_Gear == 1) {
                // Local bow origin is the left fist. Reach the exact nock slots
                // at y = +/- .68 while the grip and lower riser stay rigid.
                float relax = UNITY_ACCESS_INSTANCED_PROP(Archer,_Tension).x;
                float span = saturate((abs(v.vertex.y) - .16) / .52);
                float bend = relax * .095 * span * span;
                float slope = span < 1 ? relax * .19 * span * sign(v.vertex.y) / .52 : 0;
                v.vertex.x += v.vertex.y * (.125/.68);
                v.vertex.z += bend;
                v.normal.y -= v.normal.x * (.125/.68) + slope * v.normal.z;
                v.normal = normalize(v.normal);
            }
        }

        void surf(Input IN, inout SurfaceOutputStandard o) {
            if (_Gear == 2) {
                o.Albedo=half3(.62,.41,.21);
                o.Metallic=0;
                o.Smoothness=.34;
            } else {
                fixed4 baseColor = tex2D(_MainTex,IN.uv_MainTex);
                fixed4 packedMap = tex2D(_MetallicGlossMap,IN.uv_MainTex);
                o.Albedo=baseColor.rgb;
                o.Metallic=packedMap.r;
                o.Smoothness=packedMap.a;
            }
            o.Alpha=1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
