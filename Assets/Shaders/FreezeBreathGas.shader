// Procedural frost-breath gas for Freeze Breath's fan mesh (see FreezeBreathConeEffect).
//
// The mesh is a bent fan. uv0 = (u, v): u runs 0 (mouth) -> 1 (tip) along the
// fan, v runs -1 .. 1 across its local width. uv1 = the same point in world
// units (distance along the fan, lateral offset), so noise stays isotropic no
// matter how wide the fan has opened. Everything else -- the dense core
// stream, the soft turbulent body, the travelling "flow wave" ribbons and the
// faint rim -- is generated here, so the gas keeps churning even while the
// aim is still.
Shader "HeroFangame/FreezeBreathGas"
{
    Properties
    {
        [HDR] _CoreColor ("Core Color", Color) = (2.2, 3.4, 4.6, 1)
        [HDR] _BodyColor ("Body Color", Color) = (0.30, 0.78, 1.5, 1)
        [HDR] _WaveColor ("Flow Wave Color", Color) = (1.4, 2.6, 4.0, 1)
        [HDR] _RimColor ("Rim Color", Color) = (1.0, 2.0, 3.2, 1)
        _Intensity ("Intensity (0-1)", Range(0, 1)) = 1
        _Spread ("Spread (0 = jet, 1 = fan)", Range(0, 1)) = 0
        _NoiseScale ("Noise Scale", Float) = 0.9
        _FlowSpeed ("Flow Speed", Float) = 4.5
        _WaveFreq ("Wave Crests", Float) = 1.6
        _WaveSpeed ("Wave Speed", Float) = 7
        _WavePhase ("Wave Phase", Float) = 0
        _WaveAmp ("Wave Amplitude (v units)", Range(0, 0.6)) = 0.12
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
            Name "FreezeBreathGas"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            // Premultiplied: rgb is added in full while alpha only dims what is behind.
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _CoreColor;
                half4 _BodyColor;
                half4 _WaveColor;
                half4 _RimColor;
                float _Intensity;
                float _Spread;
                float _NoiseScale;
                float _FlowSpeed;
                float _WaveFreq;
                float _WaveSpeed;
                float _WavePhase;
                float _WaveAmp;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float2 uvw : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 uvw : TEXCOORD1;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                output.uvw = input.uvw;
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

            float fbm(float2 p)
            {
                float v = 0.0;
                float a = 0.5;
                [unroll]
                for (int k = 0; k < 3; k++)
                {
                    v += a * vnoise(p);
                    p = p * 2.03 + 17.1;
                    a *= 0.5;
                }
                return v;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float u = i.uv.x;
                float v = i.uv.y;
                float av = abs(v);
                float t = _Time.y;

                // --- Turbulent gas body: noise streams outward from the mouth, domain-warped so it billows.
                float2 np = float2(i.uvw.x * _NoiseScale - t * _FlowSpeed, i.uvw.y * _NoiseScale);
                float warp = vnoise(np * 0.55 + float2(0.0, t * 0.35));
                float n = fbm(np + warp * 1.6);

                // Streaky wind texture stretched along the flow, layered over the billowing noise.
                float streak = vnoise(float2(i.uvw.x * _NoiseScale * 0.35 - t * _FlowSpeed * 1.5, i.uvw.y * _NoiseScale * 3.2));

                float edgeNoise = (n - 0.5) * 0.5;
                float rimMask = 1.0 - smoothstep(0.45, 1.0, av + edgeNoise);
                float lenMask = smoothstep(0.0, 0.06, u)
                              * (1.0 - smoothstep(0.55, 0.98, u + edgeNoise * 0.8))
                              * (1.0 - smoothstep(0.78, 1.0, u));
                float wisp = smoothstep(0.2, 0.85, n) * (0.55 + 0.9 * streak);
                float body = rimMask * lenMask * (0.1 + 0.9 * wisp) * (1.0 - 0.3 * u);

                // --- Flow wave: travelling sinusoid, amplitude supplied by the shape's wobble energy.
                float envelope = smoothstep(0.0, 0.3, u);
                float crest = u * _WaveFreq * 6.2832 - _WavePhase;
                float wave = sin(crest) * _WaveAmp * envelope;

                // --- Core stream: bright, tight near the mouth, widening and fading toward the tip.
                float coreWidth = lerp(0.12, 0.38, u);
                float coreD = (v - wave * 0.6) / coreWidth;
                float core = exp(-coreD * coreD) * (1.0 - smoothstep(0.3, 1.0, u)) * lenMask;
                core *= 0.75 + 0.25 * n;

                // --- Wavy ribbons riding the flow, offset from each other in phase.
                float lines = 0.0;
                [unroll]
                for (int k = 0; k < 3; k++)
                {
                    float fk = (float)k;
                    float lineOffset = (fk - 1.0) * 0.5 * lerp(0.45, 1.0, u) * lerp(0.55, 1.0, _Spread);
                    float s = sin(crest * (1.0 + 0.22 * fk) + fk * 2.094) * _WaveAmp * 0.9 * envelope;
                    float d = v - (lineOffset + s);
                    float width = 0.035 + 0.03 * u;
                    float fadeAlong = smoothstep(0.04, 0.2, u) * (1.0 - smoothstep(0.5 + 0.12 * fk, 0.95, u));
                    float dn = d / width;
                    lines += exp(-dn * dn) * fadeAlong * (0.55 + 0.45 * n);
                }

                // --- Faint crisp rim so the fan outline reads (stronger as it opens up).
                float rim = smoothstep(0.82, 0.97, av) * (1.0 - smoothstep(0.97, 1.0, av));
                rim *= lenMask * (0.35 + 0.65 * n) * lerp(0.35, 1.0, _Spread);

                float3 color = body * _BodyColor.rgb
                             + core * _CoreColor.rgb
                             + lines * _WaveColor.rgb * 0.8
                             + rim * _RimColor.rgb * 1.4;

                float alpha = saturate(body * 0.3 + core * 0.3 + lines * 0.15);

                return half4(color * _Intensity, alpha * _Intensity);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
