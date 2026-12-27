Shader "Fenghuo/ShieldDomeURP"
{
    Properties
    {
        _ShieldColor ("Cyan Shield Color", Color) = (0.15, 0.92, 0.85, 0.45)
        _PulseSpeed ("Pulse Speed", Float) = 3.0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 viewDirWS : TEXCOORD1;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _ShieldColor;
                float _PulseSpeed;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 worldPos = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionHCS = TransformWorldToHClip(worldPos);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.viewDirWS = normalize(_WorldSpaceCameraPos.xyz - worldPos);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float fresnel = pow(1.0 - saturate(abs(dot(normalize(IN.normalWS), normalize(IN.viewDirWS)))), 2.2);
                float pulse = 0.75 + 0.25 * sin(_Time.y * _PulseSpeed);
                return half4(_ShieldColor.rgb * (1.0 + fresnel), saturate(_ShieldColor.a * (0.35 + fresnel) * pulse));
            }
            ENDHLSL
        }
    }
}
