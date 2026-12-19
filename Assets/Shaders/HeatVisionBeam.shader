// Procedural Heat Vision beam (see HeatVisionBeamRenderer). One shader, five
// layers picked by _Layer, each drawn on its own quad:
//   0  Outer glow      - soft red aura around the whole beam.
//   1  Flame flow      - cel-banded flame tongues and weaving curves that
//                        stream from the eye toward the target.
//   2  Core beam       - straight white-hot line with a red rim, pointed at
//                        its root.
//   3  Eye glow/flash  - red glow, plus a star flare for the anticipation peak.
//   4  Impact burst    - spiky yellow-orange starburst at the contact point.
//
// Layers 0-2 use a quad whose uv.x runs from the near end (0) to the far end
// (1) and uv.y across it. _Offset is how far that near end sits from the eye,
// so the noise stays put while the fade-out tail flies toward the target.
// Layers 3-4 use uv as a plain square centred on the quad.
Shader "HeroFangame/HeatVisionBeam"
{
    Properties
    {
        [HDR] _CoreColor ("Core Color", Color) = (2.7, 2.1, 1.9, 1)
        [HDR] _CoreRimColor ("Core Rim Color", Color) = (2.3, 0.14, 0.17, 1)
        [HDR] _HotColor ("Flame Hot Color", Color) = (1.9, 0.62, 0.1, 1)
        [HDR] _MidColor ("Flame Mid Color", Color) = (1.45, 0.13, 0.008, 1)
        [HDR] _BodyColor ("Flame Body Color", Color) = (0.88, 0.012, 0.018, 1)
        [HDR] _EdgeColor ("Flame Edge Color", Color) = (0.34, 0.0, 0.03, 1)
        [HDR] _GlowColor ("Glow Color", Color) = (0.42, 0.012, 0.012, 1)
        _Layer ("Layer (0 glow, 1 flames, 2 core, 3 eye, 4 burst)", Float) = 2
        _Alpha ("Alpha", Range(0, 1)) = 1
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
            Name "HeatVisionBeam"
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
                half4 _CoreRimColor;
                half4 _HotColor;
                half4 _MidColor;
                half4 _BodyColor;
                half4 _EdgeColor;
                half4 _GlowColor;
                float _Layer;
                // Set per renderer through a MaterialPropertyBlock.
                float _Length;
                float _Offset;
                float _HalfWidth;
                float _CoreHalf;
                float _FlameHalf;
                float _FlameStrength;
                float _Turbulence;
                float _FlowSpeed;
                float _Brightness;
                float _Alpha;
                float _Glow;
                float _Flash;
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

            // Anti-aliased hard step, for the flat cel bands.
            float band(float value, float threshold, float soft)
            {
                return smoothstep(threshold - soft, threshold + soft, value);
            }

            // Tapers both ends of the beam: a point where the tail has left the
            // eye, and a short round-off at the far end.
            float endTaper(float d)
            {
                float far = saturate((_Offset + _Length - d) / 0.18);
                float tail = _Offset > 0.001 ? saturate((d - _Offset) / 0.7) : 1.0;
                return far * tail;
            }

            half4 glowLayer(float d, float lat)
            {
                float x = lat / max(_HalfWidth * 0.55, 0.001);
                float g = exp(-x * x * 2.2);
                float root = saturate(d / 0.8);
                float flicker = 0.85 + 0.3 * vnoise(float2(d * 1.4 - _Time.y * 9.0, 2.5));
                g *= lerp(0.35, 1.0, root) * endTaper(d) * flicker;
                return half4(_GlowColor.rgb * g * _Brightness * _Alpha, 0.0);
            }

            half4 flameLayer(float d, float lat)
            {
                float t = _Time.y;
                float root = pow(saturate(d / 1.5), 0.65);
                float radius = max(_FlameHalf * lerp(0.2, 1.0, root), 0.001);
                float side = lat < 0.0 ? -1.0 : 1.0;
                float across = abs(lat) / radius;
                float along = d - t * _FlowSpeed;

                // The outline is noise along the beam, skewed by the distance
                // from the middle so each tongue curls back toward the eye as
                // it peels away from the core.
                float lean = along + across * across * 0.55;
                float n = fbm(float2(lean * 2.1, side * 3.7 + across * 0.5 - t * 1.1));
                float n2 = fbm(float2(lean * 3.6 + 9.0, lat * 5.0 + side));

                float edge = max(0.66 + (n - 0.5) * 2.0 * _Turbulence, 0.34);
                float body = saturate((edge - across) / edge);
                float heat = body * (0.72 + 0.62 * n2);

                // Broad curves of flame weaving out from the core and back.
                for (int i = 0; i < 3; i++)
                {
                    float k = (float)i;
                    float phase = d * (1.5 + k * 0.4) - t * _FlowSpeed * (1.3 + k * 0.3) + k * 2.1;
                    float y = radius * (0.5 + 0.17 * k) * sin(phase) * (i == 1 ? -1.0 : 1.0);
                    float gaps = smoothstep(0.34, 0.66, vnoise(float2(along * (0.75 + k * 0.2), k * 5.7)));
                    float thick = radius * (0.08 + 0.24 * gaps);
                    float strand = saturate(1.0 - abs(lat - y) / thick) * gaps;
                    heat = max(heat, strand * (0.5 - 0.06 * k));
                }

                heat *= endTaper(d) * saturate(d / 0.25);
                heat -= (1.0 - _FlameStrength) * 0.26;

                float soft = 0.018;
                float edgeMask = band(heat, 0.05, soft);
                half3 color = _EdgeColor.rgb;
                color = lerp(color, _BodyColor.rgb, band(heat, 0.14, soft));
                color = lerp(color, _MidColor.rgb, band(heat, 0.38, soft));
                color = lerp(color, _HotColor.rgb, band(heat, 0.66, soft));

                float alpha = edgeMask * lerp(0.82, 0.98, saturate(heat * 2.0)) * saturate(_FlameStrength * 1.6) * _Alpha;
                return half4(color * _Brightness * alpha, alpha);
            }

            half4 coreLayer(float d, float lat)
            {
                float t = _Time.y;
                float root = sqrt(saturate(d / 0.9));
                float flicker = 1.0 + (vnoise(float2(d * 3.2 - t * 26.0, 0.5)) - 0.5) * 0.3 * _Turbulence;
                float half_ = max(_CoreHalf * lerp(0.2, 1.0, root) * flicker * endTaper(d), 0.0001);
                float r = abs(lat) / half_;

                float white = 1.0 - smoothstep(0.78, 1.08, r);
                float rim = exp(-max(r - 1.0, 0.0) * max(r - 1.0, 0.0) * 2.4) * (1.0 - white);
                float present = saturate(endTaper(d) * 6.0);

                half3 color = _CoreColor.rgb * white + _CoreRimColor.rgb * rim;
                float alpha = saturate(white + rim * 0.75) * present;
                return half4(color * _Brightness * present * _Alpha, alpha * _Alpha);
            }

            float spike(float2 p, float sharp, float reach)
            {
                return exp(-abs(p.y) * sharp) * saturate(1.0 - abs(p.x) / reach);
            }

            half4 eyeLayer(float2 p)
            {
                float r2 = dot(p, p);
                float flicker = 0.88 + 0.24 * vnoise(float2(_Time.y * 24.0, 1.7));
                float glow = (exp(-r2 * 16.0) * 1.2 + exp(-r2 * 4.5) * 0.45) * _Glow * flicker;
                float hot = exp(-r2 * 90.0) * _Glow;

                float2 diag = float2(p.x + p.y, p.y - p.x) * 0.7071;
                float star = spike(p, 34.0, 1.0)
                           + spike(p.yx, 40.0, 0.72)
                           + spike(diag, 46.0, 0.5)
                           + spike(diag.yx, 46.0, 0.5);
                star *= _Flash;
                float flashCore = exp(-r2 * 28.0) * _Flash;

                half3 color = half3(2.6, 0.08, 0.07) * glow
                            + half3(4.5, 0.6, 0.55) * star
                            + half3(5.0, 3.6, 3.4) * (hot + flashCore);
                color *= saturate(1.0 - r2);
                float alpha = saturate(glow * 0.35 + flashCore);
                return half4(color * _Alpha, alpha * _Alpha);
            }

            half4 burstLayer(float2 p)
            {
                float r = length(p);
                float angle = atan2(p.y, p.x) / TWO_PI + 0.5;
                // Redrawn a few times a second, like a hand-animated burst.
                float frame = floor(_Time.y * 16.0);
                float count = 11.0;
                float slot = angle * count + hash21(float2(frame, 3.1)) * count;
                float index = fmod(floor(slot), count);
                float tri = 1.0 - abs(frac(slot) * 2.0 - 1.0);
                float reach = 0.3 + 0.65 * hash21(float2(index, frame + 11.0));
                float radius = 0.27 + tri * tri * tri * reach;

                float heat = saturate(1.0 - r / radius);
                float soft = fwidth(heat) + 0.01;
                half3 color = half3(1.7, 0.2, 0.01);
                color = lerp(color, half3(2.3, 1.05, 0.05), band(heat, 0.22, soft));
                color = lerp(color, half3(3.4, 2.8, 1.7), band(heat, 0.55, soft));

                float alpha = band(heat, 0.02, soft) * _Alpha;
                float halo = exp(-r * r * 4.0) * 0.55 * _Alpha * saturate(1.0 - r);
                return half4(color * alpha + half3(1.1, 0.14, 0.02) * halo, alpha * 0.9);
            }

            half4 frag(Varyings input) : SV_Target
            {
                if (_Layer > 2.5)
                {
                    float2 p = input.uv * 2.0 - 1.0;
                    return _Layer > 3.5 ? burstLayer(p) : eyeLayer(p);
                }

                float d = _Offset + input.uv.x * _Length;
                float lat = (input.uv.y * 2.0 - 1.0) * _HalfWidth;
                if (_Layer < 0.5) return glowLayer(d, lat);
                if (_Layer < 1.5) return flameLayer(d, lat);
                return coreLayer(d, lat);
            }
            ENDHLSL
        }
    }
}
