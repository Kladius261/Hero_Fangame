// Procedural Flare Blast effects (see FlareBlastVfx). One shader, one material,
// with the element picked by _Layer and drawn on its own quad:
//   0  Sigil ring    - thin gold rings with eight pointed spikes.
//   1  Vortex        - smoky dark tendrils with gold edges, spiralling in or out.
//   2  Core glow     - white-gold glow with a star flare.
//   3  Light beams   - rays bursting outward from the centre.
//   4  Shockwave     - expanding ring with a dark ribbon trailing inside it.
//   5  Haze          - lingering dark smoke with gold-lit edges.
//   6  Aether aura   - black flames and a gold rim around the player's square.
//   7  Shard         - a jagged chunk of debris.
//   8  Flat fill     - darkness and flash overlays.
// Output is premultiplied: rgb is added in full, alpha only dims what is behind,
// so one blend mode covers both the dark smoke and the gold light.
Shader "HeroFangame/FlareBlast"
{
    Properties
    {
        [HDR] _GoldColor ("Gold", Color) = (1.25, 0.78, 0.28, 1)
        [HDR] _WhiteColor ("White", Color) = (1.55, 1.42, 1.1, 1)
        _DarkColor ("Black", Color) = (0.022, 0.018, 0.032, 1)
        _GrayColor ("Dark Gray", Color) = (0.24, 0.2, 0.28, 1)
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
            Name "FlareBlast"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _GoldColor;
                half4 _WhiteColor;
                half4 _DarkColor;
                half4 _GrayColor;
                // Set per renderer through a MaterialPropertyBlock.
                float4 _Tint;
                float _Layer;
                float _Alpha;
                float _Progress;
                float _FxTime;   // _Time stops while the game is paused.
                float _Seed;
                float _Flow;
                float4 _QuadSize;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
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
                float v = vnoise(p) * 0.6;
                v += vnoise(p * 2.13 + 17.1) * 0.28;
                v += vnoise(p * 4.37 + 3.7) * 0.12;
                return v;
            }

            float gauss(float x, float width)
            {
                float t = x / width;
                return exp(-t * t);
            }

            // Light only: adds colour without covering what is behind.
            half4 glow(half3 color, float amount)
            {
                return half4(color * amount, saturate(amount) * 0.12);
            }

            // Paints 'top' (premultiplied) over 'bottom'.
            half4 over(half4 top, half4 bottom)
            {
                return top + bottom * (1.0 - top.a);
            }

            half4 sigil(float2 p)
            {
                float r = length(p);
                float turn = frac(atan2(p.y, p.x) / TWO_PI + 0.25 + _Seed);
                float drawn = 1.0 - smoothstep(_Progress, _Progress + 0.04, turn * 1.04);

                float ring = gauss(r - 0.66, 0.011) + gauss(r - 0.66, 0.05) * 0.35;
                float inner = gauss(r - 0.57, 0.005) * 0.6;
                float light = (ring + inner) * drawn;

                float spikes = 0.0;
                for (int i = 0; i < 8; i++)
                {
                    float angle = (i / 8.0 + _Seed * 0.25) * TWO_PI;
                    float2 dir = float2(cos(angle), sin(angle));
                    float along = dot(p, dir);
                    float across = abs(p.x * dir.y - p.y * dir.x);
                    bool cardinal = ((uint)i % 2u) == 0u;
                    float reach = cardinal ? 0.33 : 0.15;
                    float taper = saturate(1.0 - abs(along - 0.66) / reach);
                    float width = (cardinal ? 0.032 : 0.022) * taper * taper;
                    spikes = max(spikes, saturate((width - across) / 0.006) * step(0.0, along));
                }
                light += spikes * _Progress;

                half3 color = lerp(_GoldColor.rgb, _WhiteColor.rgb, saturate(spikes + gauss(r - 0.66, 0.008)));
                return glow(color, light * _Alpha);
            }

            half4 vortex(float2 p)
            {
                float r = length(p);
                float2 dir = p / max(r, 0.0001);
                float angle = atan2(p.y, p.x) / TWO_PI;
                float flow = _FxTime * _Flow;

                // Noise is sampled on the direction vector so it has no seam.
                float warp = fbm(dir * 1.7 + float2(r * 2.6 + flow, r * 1.3)) - 0.5;
                float wave = frac((angle + r * 0.55 + flow * 0.12 + _Seed) * 5.0 + warp * 1.5);
                float arm = 1.0 - abs(wave * 2.0 - 1.0);
                float breakup = fbm(dir * 3.3 + float2(r * 4.0 + flow * 1.7, _Seed * 7.0));

                // _Tint.x scales the gold edge, _Tint.y thickens the dark body.
                float body = arm * (0.45 + breakup) - 0.62 + _Tint.y + (1.0 - _Progress) * -0.35;
                float fade = smoothstep(0.08, 0.3, r) * (1.0 - smoothstep(0.65, 1.0, r));
                float smoke = smoothstep(0.0, 0.12, body) * fade;
                float edge = gauss(body - 0.02, 0.035) * fade;

                half3 dark = lerp(_DarkColor.rgb, _GrayColor.rgb, saturate((breakup - 0.45) * 2.0));
                half4 result = half4(dark * smoke * 0.92, smoke * 0.92);
                result.rgb += _GoldColor.rgb * edge * _Tint.x;
                result.a = saturate(result.a + edge * _Tint.x * 0.45);
                return result * _Alpha;
            }

            float spike(float2 p, float sharp, float reach)
            {
                return exp(-abs(p.y) * sharp) * saturate(1.0 - abs(p.x) / reach);
            }

            half4 core(float2 p)
            {
                float r2 = dot(p, p);
                float flicker = 0.9 + 0.2 * vnoise(float2(_FxTime * 27.0, 1.7));
                float soft = (exp(-r2 * 18.0) + exp(-r2 * 5.0) * 0.45) * flicker;
                float hot = exp(-r2 * 80.0);

                float2 diag = float2(p.x + p.y, p.y - p.x) * 0.7071;
                float star = (spike(p, 38.0, 1.0) + spike(p.yx, 38.0, 0.8)
                              + spike(diag, 55.0, 0.5) + spike(diag.yx, 55.0, 0.5)) * _Progress;

                float light = (soft + star) * saturate(1.0 - r2);
                half3 color = lerp(_GoldColor.rgb, _WhiteColor.rgb, saturate(hot * 2.0 + star * 0.5));
                return glow(color, (light + hot) * _Alpha);
            }

            half4 beams(float2 p)
            {
                // The quad is oversized so the longest beam fades out inside it.
                p *= _QuadSize.x;
                float light = 0.0;
                float heart = 0.0;
                for (int i = 0; i < 18; i++)
                {
                    float2 h = float2(i, _Seed * 13.0 + 3.0);
                    bool major = ((uint)i % 3u) == 0u;
                    float angle = (i + (hash21(h) - 0.5) * 0.7) / 18.0 * TWO_PI;
                    float2 dir = float2(cos(angle), sin(angle));
                    float along = dot(p, dir);
                    if (along <= 0.0)
                    {
                        continue;
                    }
                    float across = abs(p.x * dir.y - p.y * dir.x);
                    float reach = _Progress * (major ? 1.15 : 0.45 + 0.45 * hash21(h + 5.0));
                    // Beams start as a point and widen into wedges.
                    float width = (major ? 0.040 : 0.016) * (0.6 + 0.8 * hash21(h + 9.0)) * (0.12 + along);
                    float length01 = 1.0 - smoothstep(reach * 0.6, reach + 0.001, along);
                    light += gauss(across, width) * length01;
                    heart += gauss(across, width * 0.3) * length01;
                }
                float r = length(p);
                float centre = exp(-r * r * 60.0);
                half3 color = lerp(_GoldColor.rgb, _WhiteColor.rgb, saturate(heart + centre));
                return glow(color, (light * 0.55 + heart * 0.45 + centre * 1.1) * _Alpha);
            }

            half4 shockwave(float2 p)
            {
                float r = length(p);
                float2 dir = p / max(r, 0.0001);
                float ragged = (fbm(dir * 5.0 + float2(_FxTime * 1.5, _Seed)) - 0.5) * 0.06;
                float radius = _Progress * 0.92 + ragged;
                float d = r - radius;

                float line0 = gauss(d, 0.008);
                float haze = gauss(d, 0.04) * 0.28 + saturate(1.0 + d / 0.3) * step(d, 0.0) * 0.04;

                // Dark ribbon just inside the bright edge, broken into strips.
                float strips = smoothstep(0.42, 0.62, fbm(dir * 7.0 + float2(r * 3.0 - _FxTime * 2.0, 4.0)));
                float ribbon = gauss(d + 0.07, 0.035) * strips * saturate(_Progress * 3.0);

                half4 result = half4(_DarkColor.rgb * ribbon, ribbon * 0.85);
                half3 color = lerp(_GoldColor.rgb, _WhiteColor.rgb, line0);
                result.rgb += color * (line0 + haze);
                result.a = saturate(result.a + line0 * 0.3);
                return result * _Alpha * (1.0 - smoothstep(0.93, 1.0, r));
            }

            half4 haze(float2 p)
            {
                float r = length(p);
                float2 q = p * 3.2 + float2(_Seed * 11.0, -_FxTime * 0.35);
                float n = fbm(q + fbm(q * 1.6 - _FxTime * 0.5) * 0.9 - p / max(r, 0.001) * _Progress * 1.5);
                float ringShape = smoothstep(0.05, 0.45, r) * (1.0 - smoothstep(0.55, 1.0, r));
                float body = smoothstep(0.46, 0.66, n) * ringShape;
                float rim = gauss(n - 0.47, 0.022) * ringShape;

                half3 color = lerp(_DarkColor.rgb, _GrayColor.rgb, smoothstep(0.55, 0.8, n));
                half4 result = half4(color * body * 0.75, body * 0.75);
                result.rgb += _GoldColor.rgb * rim * 0.28;
                return result * _Alpha;
            }

            half4 aura(float2 p)
            {
                // World units from the player's centre (the quad sits 0.45 above).
                float2 w = p * _QuadSize.xy * 0.5 + float2(0.0, 0.45);
                float t = _FxTime;
                float2 q = abs(w) - float2(0.5, 0.5);
                float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0);

                // Flames lick upward and sideways, more the higher they are.
                float up = saturate(w.y + 0.6);
                float n = fbm(float2(w.x * 3.4 + _Seed, w.y * 2.2 - t * 2.6));
                float n2 = fbm(float2(w.x * 6.0 - 4.0, w.y * 4.5 - t * 4.1));
                float reach = (0.08 + up * 0.75) * saturate(n * 1.6 - 0.25) + (n2 - 0.5) * 0.22 * up;
                reach *= _Progress;

                float flame = 1.0 - smoothstep(reach - 0.02, reach + 0.02, d - 0.05);
                flame *= 1.0 - smoothstep(0.9, 1.3, w.y);
                float edge = gauss(d - 0.05 - reach, 0.03) * saturate(reach * 6.0) * (1.0 - smoothstep(0.9, 1.3, w.y));
                float rim = gauss(max(d, 0.0), 0.085) * (0.8 + 0.3 * n2) * _Progress;

                half4 result = half4(_DarkColor.rgb * flame * 0.95, flame * 0.95);
                result.rgb += _GoldColor.rgb * (edge * 0.65 + rim * 0.85);
                result.a = saturate(result.a + rim * 0.3);
                return result * _Alpha;
            }

            half4 shard(float2 p)
            {
                float r = length(p);
                // A five-cornered polygon with straight, hard edges.
                float i = floor((atan2(p.y, p.x) / TWO_PI + 0.5) * 5.0);
                float a = 0.3 + 0.68 * hash21(float2(i % 5.0, _Seed));
                float b = 0.3 + 0.68 * hash21(float2((i + 1.0) % 5.0, _Seed));
                float from = (i / 5.0 - 0.5) * TWO_PI;
                float to = ((i + 1.0) / 5.0 - 0.5) * TWO_PI;
                float2 va = a * float2(cos(from), sin(from));
                float2 edge = b * float2(cos(to), sin(to)) - va;
                float2 ray = p / max(r, 0.001);
                float radius = (va.x * edge.y - va.y * edge.x) / (ray.x * edge.y - ray.y * edge.x);
                float soft = fwidth(r) + 0.001;
                float inside = 1.0 - smoothstep(radius - soft, radius + soft, r);

                // The side facing the blast catches gold light.
                float lit = smoothstep(0.55, 0.95, r / radius) * saturate(dot(p / max(r, 0.001), _Tint.xy) * 1.5);
                half3 color = lerp(_DarkColor.rgb, _GrayColor.rgb, step(0.0, p.x * 0.6 + p.y));
                color += _GoldColor.rgb * lit * 0.8;
                return half4(color * inside, inside) * _Alpha;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 p = input.uv * 2.0 - 1.0;
                if (_Layer < 0.5) return sigil(p);
                if (_Layer < 1.5) return vortex(p);
                if (_Layer < 2.5) return core(p);
                if (_Layer < 3.5) return beams(p);
                if (_Layer < 4.5) return shockwave(p);
                if (_Layer < 5.5) return haze(p);
                if (_Layer < 6.5) return aura(p);
                if (_Layer < 7.5) return shard(p);
                return half4(_Tint.rgb, 1.0) * _Alpha;
            }
            ENDHLSL
        }
    }
}
