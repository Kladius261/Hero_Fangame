// Procedural frost-breath gas for Freeze Breath (see FreezeBreathConeEffect).
//
// One shader, three stacked layers (picked by _Layer), each drawn on its own
// mesh that follows the same bent fan:
//   0  Frost mist   - three nested billowing clouds (outer, middle, inner) that
//                     get narrower, brighter and clearer toward the middle.
//   1  Flow waves   - separate wind strands coiling around the core and mist
//                     (drawn twice: the far halves behind, the near halves in front).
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
        _WaveSide ("Wave Side (-1 back, 1 front)", Float) = 1
        _MistTier ("Mist Tier (0 outer, 1 middle, 2 inner)", Float) = 0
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
                float _WaveSide;
                float _MistTier;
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
                float2 uvh : TEXCOORD2;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 uvw : TEXCOORD1;
                float2 uvh : TEXCOORD2;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                output.uvw = input.uvw;
                output.uvh = input.uvh;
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

            // Cellular "puff" noise: 1 at the middle of a round lump, falling off
            // toward the creases between lumps. Gives smoke its cauliflower edge.
            float puffs(float2 p, float time)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float nearest = 1.5;
                [unroll]
                for (int y = -1; y <= 1; y++)
                {
                    [unroll]
                    for (int x = -1; x <= 1; x++)
                    {
                        float2 cell = float2(x, y);
                        float h = hash21(i + cell);
                        float h2 = hash21(i + cell + 37.2);
                        // Each lump churns slowly around its own cell.
                        float2 centre = cell + 0.5 + 0.35 * sin(time + 6.2832 * float2(h, h2));
                        nearest = min(nearest, length(centre - f));
                    }
                }
                return saturate(1.0 - nearest);
            }

            // ---------------------------------------------------------------
            // Layer 0: frost mist -- the billowing volume of the gas, drawn as
            // three nested clouds (_MistTier 0 outer, 1 middle, 2 inner). Each
            // one further in is narrower, brighter and crisper edged, and
            // scrolls at its own speed, which gives the plume its depth.
            // ---------------------------------------------------------------
            half4 MistLayer(Varyings i)
            {
                float u = i.uv.x;
                float v = i.uv.y;
                float t = _Time.y;
                float tier = saturate(_MistTier * 0.5);      // 0 outer .. 1 inner
                float mid = saturate(1.0 - abs(_MistTier - 1.0));
                float inner = saturate(_MistTier - 1.0);
                float outer = saturate(1.0 - _MistTier);

                // Lump size and drift speed differ per tier (parallax).
                float cellScale = outer * 1.15 + mid * 1.45 + inner * 1.8;
                float speed = outer * 2.4 + mid * 3.6 + inner * 5.2;
                float2 wp = float2(i.uvw.x - t * speed, i.uvw.y) * cellScale + _MistTier * 11.3;

                float2 np = float2(i.uvw.x * _NoiseScale - t * _FlowSpeed, i.uvw.y * _NoiseScale) + _MistTier * 5.7;
                float warp = vnoise(np * 0.5 + float2(0.0, t * 0.35));
                float n = fbm(np + warp * 1.8);

                float big = puffs(wp * 0.8 + warp * 0.6, t * 0.9);
                float small = puffs(wp * 1.9 + warp, t * 1.4);
                float lumps = saturate(big * 0.72 + small * 0.45);

                // Rounded, lumpy outline: distance from the plume's axis, closing
                // into a domed head at the tip.
                float head = max(0.0, (u - 0.66) / 0.34);
                float dist = length(float2(head * 1.1, v * 1.22)) + (0.55 - lumps) * 0.5 + (n - 0.5) * 0.14;

                float softness = outer * 0.42 + mid * 0.22 + inner * 0.13;
                float shell = 1.0 - smoothstep(0.96 - softness, 0.96, dist);
                float lenMask = smoothstep(0.0, 0.05, u) * (1.0 - smoothstep(0.9, 1.0, u));
                float cloud = shell * lenMask;

                // Cumulus shading: lump crowns catch light, creases stay dim.
                float shade = 0.55 + 0.75 * lumps + 0.35 * (n - 0.5);
                // A lit band just inside the outline separates this cloud from the one behind it.
                float lip = smoothstep(0.96 - softness - 0.28, 0.96 - softness, dist) * shell;
                lip *= lerp(0.35, 1.0, _Spread);

                float3 tint = outer * _BodyColor.rgb * 0.42
                            + mid * _BodyColor.rgb * float3(0.82, 0.74, 0.66)
                            + inner * lerp(_BodyColor.rgb, _CoreColor.rgb, 0.3) * 0.47;
                float opacity = outer * 0.42 + mid * 0.55 + inner * 0.62;
                float tipFade = 1.0 - 0.35 * u * (1.0 - tier * 0.5);

                // Ordinary alpha compositing (not additive), so each inner cloud
                // sits in front of the one around it instead of summing to white.
                float alpha = saturate(cloud * opacity * (0.6 + 0.6 * lumps) * tipFade);
                float3 color = tint * (shade * alpha * (1.0 + 0.1 * tier) + cloud * lip * (0.1 + 0.08 * tier));
                return half4(color * _Intensity, alpha * _Intensity);
            }

            // ---------------------------------------------------------------
            // Layer 1: flow waves -- separate wind strands of different
            // origins, thicknesses and opacities, coiling around the core.
            // Each strand is a flattened helix: the half turning toward the
            // viewer is drawn on the front mesh (_WaveSide = 1, over the core),
            // the half turning away on the back mesh (_WaveSide = -1, under it).
            // ---------------------------------------------------------------
            #define STRAND_COUNT 7

            // x = origin along the breath, y = end, z = lateral offset (v), w = coil radius (v)
            static const float4 kStrandPath[STRAND_COUNT] =
            {
                float4(0.02, 0.76,  0.00, 0.46),
                float4(0.06, 0.95,  0.08, 0.58),
                float4(0.19, 0.99, -0.42, 0.33),
                float4(0.28, 1.00,  0.44, 0.31),
                float4(0.43, 1.00,  0.14, 0.52),
                float4(0.33, 0.99, -0.54, 0.26),
                float4(0.12, 0.82,  0.26, 0.40)
            };

            // x = coils along the breath, y = phase, z = thickness (world units), w = opacity
            static const float4 kStrandLook[STRAND_COUNT] =
            {
                float4(1.15, 0.0, 0.095, 1.00),
                float4(0.90, 3.1, 0.190, 0.45),
                float4(1.40, 1.2, 0.078, 0.90),
                float4(1.10, 4.2, 0.140, 0.62),
                float4(1.45, 0.8, 0.085, 0.78),
                float4(0.95, 5.3, 0.230, 0.30),
                float4(1.30, 5.9, 0.064, 0.70)
            };

            half4 WaveLayer(Varyings i)
            {
                float u = i.uv.x;
                float v = i.uv.y;
                float gu = u * _LengthScale;
                float halfWidth = i.uvh.x;
                float t = _Time.y;

                float n = vnoise(float2(i.uvw.x * 1.1 - t * 3.0, i.uvw.y * 1.6));
                float open = lerp(0.6, 1.0, _Spread);
                // Extra coil while the aim is sweeping.
                float energy = saturate((_WaveAmp - 0.05) / 0.13);

                float lines = 0.0;
                [unroll]
                for (int k = 0; k < STRAND_COUNT; k++)
                {
                    float fk = (float)k;
                    float4 path = kStrandPath[k];
                    float4 look = kStrandLook[k];

                    // Origins drift back and forth so no strand is nailed to one spot.
                    float origin = path.x + 0.045 * sin(t * (1.3 + 0.17 * fk) + fk * 2.3);
                    float life = saturate((gu - origin) / max(0.05, path.y - origin));
                    float taper = smoothstep(0.0, 0.25, life) * (1.0 - smoothstep(0.6, 1.0, life));

                    float theta = gu * look.x * 6.2832 - _WavePhase * (0.55 + 0.05 * fk) + look.y;
                    float radius = path.w * (1.0 + 0.45 * energy) * open;
                    float lateral = path.z * open * lerp(0.75, 1.0, gu) + radius * sin(theta)
                                  + 0.05 * open * sin(theta * 2.3 + look.y * 3.0);

                    float front = smoothstep(-0.3, 0.3, cos(theta));
                    float side = _WaveSide > 0.0 ? front : 1.0 - front;

                    // Thickness is in world units, so strands keep their own size
                    // however wide the fan is; nearer halves look a little fatter.
                    float width = look.z * (0.4 + 0.6 * taper) * lerp(0.75, 1.2, front) * lerp(0.6, 1.0, _Spread);
                    float d = (v - lateral) * halfWidth / max(width, 0.005);
                    float glow = exp(-d * d) + 0.22 * exp(-d * d * 0.14);

                    float packet = 0.65 + 0.35 * sin(gu * 13.0 - t * 9.0 + fk * 1.9);
                    lines += glow * taper * side * look.w * packet * (0.55 + 0.8 * n);
                }

                lines *= 1.0 - smoothstep(0.84, 1.0, abs(v));

                // The far half of each coil is dimmer and ducks behind the core stream.
                float depthFade = 1.0;
                if (_WaveSide < 0.0)
                {
                    float vc = v / 0.26;
                    float behindCore = exp(-vc * vc) * (1.0 - smoothstep(0.38, 0.62, gu));
                    depthFade = 0.58 * (1.0 - 0.8 * behindCore);
                }
                lines *= depthFade;

                float alpha = saturate(lines * 0.22);
                float3 color = lines * _WaveColor.rgb * 0.78;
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

                float3 color = halo * _CoreColor.rgb * 0.26 * flicker
                             + hot * (_CoreColor.rgb + float3(1.2, 1.2, 1.2)) * (0.9 + 0.5 * n);
                float alpha = saturate(halo * 0.22 + hot * 0.25);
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
