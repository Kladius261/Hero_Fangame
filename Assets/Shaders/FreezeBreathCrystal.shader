// Faceted ice crystals for Freeze Breath's contact frost (see
// FreezeBreathContactFrost). Unlit and driven entirely by vertex color: each
// spike is two differently-lit facets, brightened toward the tip so it
// catches HDR bloom like a glint of ice.
Shader "HeroFangame/FreezeBreathCrystal"
{
    Properties
    {
        _Intensity ("Intensity", Range(0, 4)) = 1.4
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "FreezeBreathCrystal"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Intensity;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // uv.y: 0 at the crystal's base, 1 at its tip. uv.x: 0 on the outer edge, 1 on the central ridge.
                float tip = smoothstep(0.55, 1.0, i.uv.y);
                float ridge = smoothstep(0.7, 1.0, i.uv.x);
                float shade = lerp(0.55, 1.0, i.uv.y) + tip * 0.9 + ridge * 0.35;
                float3 rgb = i.color.rgb * shade * _Intensity;
                float a = i.color.a;
                return half4(rgb * a, a * 0.85);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
