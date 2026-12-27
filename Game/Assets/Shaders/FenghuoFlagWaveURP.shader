Shader "Fenghuo/FlagWaveURP"
{
    Properties
    {
        _BaseColor ("Faction Banner Color", Color) = (0.09, 0.64, 0.58, 1)
        _EmblemColor ("Emblem Gold", Color) = (0.91, 0.82, 0.55, 1)
        _WaveSpeed ("Wind Speed", Float) = 4.5
        _WaveAmp ("Wave Amplitude", Float) = 0.18
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _EmblemColor;
                float _WaveSpeed;
                float _WaveAmp;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                float3 pos = IN.positionOS.xyz;
                float pinFactor = IN.uv.x;
                pos.z += sin(_Time.y * _WaveSpeed + pos.x * 5.0 + pos.y * 2.0) * _WaveAmp * pinFactor;
                OUT.positionHCS = TransformObjectToHClip(pos);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float border = step(0.08, IN.uv.x) * step(0.08, 1.0 - IN.uv.x) * step(0.08, IN.uv.y) * step(0.08, 1.0 - IN.uv.y);
                return lerp(_EmblemColor, _BaseColor, border);
            }
            ENDHLSL
        }
    }
}
