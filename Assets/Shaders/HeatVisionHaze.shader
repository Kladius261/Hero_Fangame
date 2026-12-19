// Heat shimmer hugging the Heat Vision beam (see HeatVisionBeamRenderer).
// Re-samples the 2D renderer's camera sorting layer texture with a rippling
// offset, so it must be drawn on the "CameraSortingLayer" sorting layer, the
// same as the existing HeatVisionDistortion sprite. uv.x runs from the near
// end of the beam to the far end, uv.y across it.
Shader "HeroFangame/HeatVisionHaze"
{
    Properties
    {
        [HDR] _TintColor ("Shimmer Tint", Color) = (0.085, 0.006, 0.014, 1)
        _Distortion ("Distortion (screen UV)", Range(0, 0.03)) = 0.006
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
            Name "HeatVisionHaze"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _TintColor;
                float _Distortion;
                // Set per renderer through a MaterialPropertyBlock.
                float _Length;
                float _Offset;
                float _HalfWidth;
                float _CoreHalf;
                float _HazeStrength;
                float _FlowSpeed;
                float _Alpha;
            CBUFFER_END

            TEXTURE2D(_CameraSortingLayerTexture);
            SAMPLER(sampler_CameraSortingLayerTexture);

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 screenPos : TEXCOORD1;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                output.screenPos = ComputeScreenPos(output.positionCS);
                return output;
            }

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float vnoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = hash21(i);
                float b = hash21(i + float2(1, 0));
                float c = hash21(i + float2(0, 1));
                float d = hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            half4 frag(Varyings input) : SV_Target
            {
                float d = _Offset + input.uv.x * _Length;
                float v = input.uv.y * 2.0 - 1.0;
                float lat = v * _HalfWidth;
                float along = d - _Time.y * _FlowSpeed * 0.6;
                float rise = lat * 3.0 - _Time.y * 2.0;

                float2 offset = float2(
                    vnoise(float2(along * 2.2, rise * 1.3)) - 0.5,
                    vnoise(float2(along * 2.8 + 31.0, rise * 1.7)) - 0.5);

                // Clear of the core so the beam itself stays crisp, and faded
                // out at every outer edge so there is no visible seam.
                float mask = smoothstep(_CoreHalf * 1.3, _CoreHalf * 3.0, abs(lat))
                           * (1.0 - smoothstep(0.55, 1.0, abs(v)))
                           * saturate(d / 1.0)
                           * saturate((_Offset + _Length - d) / 0.9)
                           * saturate((d - _Offset) / 0.5)
                           * _Alpha;

                float2 screenUv = input.screenPos.xy / input.screenPos.w;
                float2 sampleUv = screenUv + offset * _Distortion * _HazeStrength * 2.0;
                half3 scene = SAMPLE_TEXTURE2D(_CameraSortingLayerTexture, sampler_CameraSortingLayerTexture, sampleUv).rgb;

                float ripple = smoothstep(0.6, 0.92, vnoise(float2(along * 1.1 - rise * 0.6, rise * 3.4)));
                scene += _TintColor.rgb * ripple * _HazeStrength;

                return half4(scene, saturate(mask));
            }
            ENDHLSL
        }
    }
}
