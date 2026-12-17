// Procedural frost-breath gas for Freeze Breath (see FreezeBreathConeEffect).
//
// One shader, three stacked layers (picked by _Layer), each drawn on its own
// mesh that follows the same bent fan:
//   0  Frost mist   - the wide, billowing, translucent volume of the gas.
//   1  Flow waves   - wobbly streamers riding the wind, curving with the aim.
//   2  Core stream  - the short, hot, bright jet at the heart of the breath.
//
// uv0 = (u, v): u runs 0 (mouth) -> 1 (end of THIS layer's mesh), v runs
// -1 .. 1 across the layer's local width. uv1 = the same point in world units
// (distance along the fan, lateral offset), so noise stays isotropic no matter
// how wide the fan has opened. _LengthScale is the layer's length as a
// fraction of the full breath, so waves line up between layers.
Shader "HeroFangame/FreezeBreathGas"
{
    Properties
    {
        [HDR] _CoreColor ("Core Color", Color) = (2.2, 3.4, 4.6, 1)
        [HDR] _BodyColor ("Mist Color", Color) = (0.30, 0.78, 1.5, 1)
        [HDR] _WaveColor ("Flow Wave Color", Color) = (1.4, 2.6, 4.0, 1)
        [HDR] _RimColor ("Rim Color", Color) = (1.0, 2.0, 3.2, 1)
        _Layer ("Layer (0 mist, 1 waves, 2 core)", Float) = 0
        _LengthScale ("Layer Length / Full Length", Float) = 1
        _Intensity ("Intensity (0-1)", Range(0, 1)) = 1
        _Spread ("Spread (0 = thin line, 1 = fan)", Range(0, 1)) = 0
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
                float _Layer;
                float _LengthScale;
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

            // ---------------------------------------------------------------
            // Layer 0: frost mist -- the billowing volume of the gas.
            // ---------------------------------------------------------------
            half4 MistLayer(Varyings i)
            {
                float u = i.uv.x;
                float av = abs(i.uv.y);
                float t = _Time.y;

                // Fine turbulence streaming out of the mouth, domain-warped so it billows...
                float2 np = float2(i.uvw.x * _NoiseScale - t * _FlowSpeed, i.uvw.y * _NoiseScale);
                float warp = vnoise(np * 0.5 + float2(0.0, t * 0.35));
                float n = fbm(np + warp * 1.8);

                // ...plus big slow puffs that give the cloud its volume, growing as it spreads.
                float2 pp = float2(i.uvw.x * 0.32 - t * 1.4, i.uvw.y * 0.32);
                float puff = vnoise(pp + warp);
                float streak = vnoise(float2(i.uvw.x * _NoiseScale * 0.3 - t * _FlowSpeed * 1.4, i.uvw.y * _NoiseScale * 2.6));

                float edgeNoise = (n - 0.5) * 0.6 + (puff - 0.5) * 0.5;
                float edge = 1.0 - smoothstep(0.5, 1.0, av + edgeNoise);
                float lenMask = smoothstep(0.0, 0.05, u)
                              * (1.0 - smoothstep(0.6, 1.0, u + edgeNoise * 0.7))
                              * (1.0 - smoothstep(0.82, 1.0, u));

                // Densest along the middle of the fan, thinning toward the rim and the tip.
                float centerDense = 1.0 - 0.55 * smoothstep(0.0, 1.0, av);
                float tipFade = 1.0 - 0.45 * u;
                float wisp = smoothstep(0.18, 0.8, n) * (0.55 + 0.9 * streak);
                float volume = (0.22 + 0.78 * wisp) * (0.7 + 0.6 * puff);
                float body = edge * lenMask * volume * centerDense * tipFade;

                // Crisp pale rim so the sector outline still reads.
                float rim = smoothstep(0.8, 0.96, av) * (1.0 - smoothstep(0.96, 1.0, av));
                rim *= lenMask * (0.3 + 0.7 * n) * lerp(0.25, 1.0, _Spread);

                float3 color = body * _BodyColor.rgb * 1.15 + rim * _RimColor.rgb * 1.2;
                float alpha = saturate(body * 0.62 + rim * 0.1);
                return half4(color * _Intensity, alpha * _Intensity);
            }

            // ---------------------------------------------------------------
            // Layer 1: flow waves -- wobbly wind streamers across the fan.
            // ---------------------------------------------------------------
            half4 WaveLayer(Varyings i)
            {
                float u = i.uv.x;
                float v = i.uv.y;
                float gu = u * _LengthScale;
                float t = _Time.y;

                float n = vnoise(float2(i.uvw.x * 0.9 - t * 2.5, i.uvw.y * 0.9));
                float envelope = smoothstep(0.0, 0.25, gu);
                float crest = gu * _WaveFreq * 6.2832 - _WavePhase;

                float lines = 0.0;
                [unroll]
                for (int k = 0; k < 5; k++)
                {
                    float fk = (float)k;
                    float side = (fk - 2.0) * 0.5;
                    // Streamers fan out with the breath and swell as they travel.
                    float lineOffset = side * 0.82 * lerp(0.3, 1.0, gu) * lerp(0.55, 1.0, _Spread);
                    float amp = _WaveAmp * (0.7 + 1.1 * gu) + 0.025;
                    float s = sin(crest * (1.0 + 0.18 * fk) + fk * 2.094 + side * 1.3) * amp * envelope;
                    float d = v - (lineOffset + s);
                    float width = 0.03 + 0.03 * gu;
                    float dn = d / width;

                    // Each streamer starts and ends at its own distance, and carries bright
                    // packets that slide outward so the wind visibly flows.
                    float startFade = smoothstep(0.03 + 0.03 * fk, 0.2 + 0.03 * fk, gu);
                    float endFade = 1.0 - smoothstep(0.55 + 0.09 * (2.0 - abs(side) * 2.0), 0.97, gu);
                    float packet = 0.55 + 0.45 * sin(gu * 17.0 - t * 9.0 + fk * 1.9);
                    lines += exp(-dn * dn) * startFade * endFade * packet * (0.6 + 0.5 * n);
                }

                float alpha = saturate(lines * 0.2);
                float3 color = lines * _WaveColor.rgb * 0.75;
                return half4(color * _Intensity, alpha * _Intensity);
            }

            // ---------------------------------------------------------------
            // Layer 2: core stream -- short, hot, bright jet at the centre.
            // ---------------------------------------------------------------
            half4 CoreLayer(Varyings i)
            {
                float u = i.uv.x;
                float v = i.uv.y;
                float gu = u * _LengthScale;
                float t = _Time.y;

                float n = fbm(float2(i.uvw.x * 1.4 - t * _FlowSpeed * 1.6, i.uvw.y * 1.8));

                // Follow the wave a little so the core snakes with the flow.
                float envelope = smoothstep(0.0, 0.3, gu);
                float wave = sin(gu * _WaveFreq * 6.2832 - _WavePhase) * _WaveAmp * envelope;
                float dv = v - wave * 0.5;
                float av = abs(dv);

                // Teardrop: tight at the mouth, bulging, then tapering to a point at the end.
                float lenMask = smoothstep(0.0, 0.04, u) * (1.0 - smoothstep(0.35, 1.0, u));
                float halo = exp(-pow(max(av, 0.0) / lerp(0.75, 0.55, u), 2.0)) * lenMask;
                float hot = exp(-pow(av / lerp(0.34, 0.2, u), 2.0)) * lenMask;
                float flicker = 0.7 + 0.6 * n;

                float3 color = halo * _CoreColor.rgb * 0.5 * flicker
                             + hot * (_CoreColor.rgb + float3(1.2, 1.2, 1.2)) * (0.9 + 0.5 * n);
                float alpha = saturate(halo * 0.28 + hot * 0.25);
                return half4(color * _Intensity, alpha * _Intensity);
            }

            half4 frag(Varyings i) : SV_Target
            {
                if (_Layer < 0.5)
                {
                    return MistLayer(i);
                }
                if (_Layer < 1.5)
                {
                    return WaveLayer(i);
                }
                return CoreLayer(i);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
