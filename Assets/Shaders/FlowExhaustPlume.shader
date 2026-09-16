Shader "NozzleViz/FlowExhaustPlume"
{
    Properties
    {
        _Intensity ("Intensity", Range(0, 8)) = 1.8
        _Alpha ("Alpha", Range(0, 1)) = 1
        _AxialFadePower ("Axial Fade Power", Range(0.1, 6)) = 2.2
        _SilhouetteSoftness ("Silhouette Softness", Range(0, 1)) = 0.55
        _NoiseStrength ("Noise Strength", Range(0, 1)) = 0.18
        _NoiseScale ("Noise Scale", Range(0.1, 20)) = 6
        _FlickerSpeed ("Flicker Speed", Range(0, 20)) = 4
        [HideInInspector] _SrcBlend ("Source Blend", Float) = 5
        [HideInInspector] _DstBlend ("Destination Blend", Float) = 1
        [HideInInspector] _ZWrite ("ZWrite", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
        }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float _Intensity;
            float _Alpha;
            float _AxialFadePower;
            float _SilhouetteSoftness;
            float _NoiseStrength;
            float _NoiseScale;
            float _FlickerSpeed;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewDirWS : TEXCOORD2;
                float2 uv : TEXCOORD3;
                float4 color : COLOR;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs positionInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionHCS = positionInputs.positionCS;
                output.positionWS = positionInputs.positionWS;
                output.normalWS = normalize(TransformObjectToWorldNormal(input.normalOS));
                output.viewDirWS = GetWorldSpaceViewDir(positionInputs.positionWS);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float axialT = saturate(input.uv.x);
                float axialFade = pow(saturate(1.0 - axialT), _AxialFadePower);
                float facing = abs(dot(normalize(input.normalWS), normalize(input.viewDirWS)));
                float softEdge = lerp(1.0, smoothstep(0.02, 0.72, facing), _SilhouetteSoftness);
                float noiseA = Hash21(input.uv * _NoiseScale + _Time.yy * _FlickerSpeed);
                float noiseB = Hash21(input.uv.yx * (_NoiseScale * 0.63) - _Time.yy * (_FlickerSpeed * 0.47));
                float noise = lerp(1.0 - _NoiseStrength, 1.0 + _NoiseStrength, noiseA * 0.65 + noiseB * 0.35);

                half3 color = input.color.rgb * _Intensity * noise;
                half alpha = input.color.a * _Alpha * axialFade * softEdge * noise;
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
