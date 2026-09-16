Shader "NozzleViz/URPVertexColorLit"
{
    Properties
    {
        _AmbientStrength ("Ambient Strength", Range(0, 1)) = 0.42
        _DiffuseStrength ("Diffuse Strength", Range(0, 1)) = 0.5
        _RimStrength ("Rim Strength", Range(0, 1)) = 0.14
        _Opacity ("Opacity", Range(0, 1)) = 1
        _ClipEnabled ("Clip Enabled", Float) = 0
        _ClipPlanePosition ("Clip Plane Position", Vector) = (0, 0, 0, 0)
        _ClipPlaneNormal ("Clip Plane Normal", Vector) = (1, 0, 0, 0)
        _ClipInvert ("Clip Invert", Float) = 0
        [HideInInspector] _SrcBlend ("Source Blend", Float) = 1
        [HideInInspector] _DstBlend ("Destination Blend", Float) = 0
        [HideInInspector] _ZWrite ("ZWrite", Float) = 1
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            float _AmbientStrength;
            float _DiffuseStrength;
            float _RimStrength;
            float _Opacity;
            float _ClipEnabled;
            float4 _ClipPlanePosition;
            float4 _ClipPlaneNormal;
            float _ClipInvert;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewDirWS : TEXCOORD2;
                float4 color : COLOR;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs positionInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normalInputs = GetVertexNormalInputs(input.normalOS);
                output.positionHCS = positionInputs.positionCS;
                output.positionWS = positionInputs.positionWS;
                output.normalWS = normalize(normalInputs.normalWS);
                output.viewDirWS = GetWorldSpaceViewDir(positionInputs.positionWS);
                output.color = input.color;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                if (_ClipEnabled > 0.5)
                {
                    float3 clipNormal = normalize(_ClipPlaneNormal.xyz);
                    float signedDistance = dot(input.positionWS - _ClipPlanePosition.xyz, clipNormal);
                    if (_ClipInvert > 0.5)
                        signedDistance = -signedDistance;
                    clip(signedDistance);
                }

                half3 normal = normalize(input.normalWS);
                half3 viewDir = normalize(input.viewDirWS);
                Light mainLight = GetMainLight();
                half ndotl = saturate(dot(normal, normalize(mainLight.direction)));
                half rim = pow(1.0 - saturate(dot(normal, viewDir)), 2.0) * _RimStrength;
                half lighting = _AmbientStrength + ndotl * _DiffuseStrength + rim;
                half3 color = input.color.rgb * saturate(lighting);
                return half4(color, input.color.a * _Opacity);
            }
            ENDHLSL
        }
    }
}
