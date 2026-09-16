Shader "NozzleViz/VertexColorSoftLit"
{
    Properties
    {
        _AmbientStrength ("Ambient Strength", Range(0, 1)) = 0.48
        _DiffuseStrength ("Diffuse Strength", Range(0, 1)) = 0.52
        _RimStrength ("Rim Strength", Range(0, 1)) = 0.18
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 150

        Pass
        {
            Tags { "LightMode"="ForwardBase" }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "Lighting.cginc"

            float _AmbientStrength;
            float _DiffuseStrength;
            float _RimStrength;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 color : COLOR;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float3 worldNormal : TEXCOORD0;
                float3 worldViewDir : TEXCOORD1;
                float4 color : COLOR;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                float3 worldPosition = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldViewDir = UnityWorldSpaceViewDir(worldPosition);
                o.color = v.color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 normal = normalize(i.worldNormal);
                float3 lightDir = normalize(_WorldSpaceLightPos0.xyz);
                float diffuse = saturate(dot(normal, lightDir));
                float rim = pow(1.0 - saturate(dot(normal, normalize(i.worldViewDir))), 2.0);
                float lighting = _AmbientStrength + diffuse * _DiffuseStrength;
                float3 color = i.color.rgb * lighting + rim * _RimStrength;
                return fixed4(saturate(color), i.color.a);
            }
            ENDCG
        }
    }
    Fallback "Unlit/Color"
}
