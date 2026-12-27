using UnityEngine;

namespace HeroFangame.Player
{
    /// <summary>How hard Heat Vision is currently firing.</summary>
    public enum HeatVisionVariation { Tap, Sustain, Powered }

    /// <summary>
    /// Everything that differs between the Tap, Sustain and Powered looks.
    /// Widths are half-widths in world units.
    /// </summary>
    [System.Serializable]
    public struct HeatVisionBeamProfile
    {
        public float coreHalfWidth;
        public float flameHalfWidth;
        public float glowHalfWidth;
        [Range(0f, 1f)] public float flameStrength;
        public float turbulence;
        public float flowSpeed;
        public float brightness;
        public float hazeStrength;
        [Tooltip("Drifting embers per second for every world unit of beam.")]
        public float embersPerUnit;
        [Tooltip("Sparks per second thrown off the contact point.")]
        public float impactSparks;
        public float eyeSize;
        [Tooltip("Scale of the impact starburst, relative to the impact effect's base size.")]
        public float impactScale;

        public static HeatVisionBeamProfile Lerp(HeatVisionBeamProfile a, HeatVisionBeamProfile b, float t)
        {
            return new HeatVisionBeamProfile
            {
                coreHalfWidth = Mathf.Lerp(a.coreHalfWidth, b.coreHalfWidth, t),
                flameHalfWidth = Mathf.Lerp(a.flameHalfWidth, b.flameHalfWidth, t),
                glowHalfWidth = Mathf.Lerp(a.glowHalfWidth, b.glowHalfWidth, t),
                flameStrength = Mathf.Lerp(a.flameStrength, b.flameStrength, t),
                turbulence = Mathf.Lerp(a.turbulence, b.turbulence, t),
                // Not interpolated: a changing speed would scrub the
                // time-based flame noise, so it switches at the halfway point.
                flowSpeed = t < 0.5f ? a.flowSpeed : b.flowSpeed,
                brightness = Mathf.Lerp(a.brightness, b.brightness, t),
                hazeStrength = Mathf.Lerp(a.hazeStrength, b.hazeStrength, t),
                embersPerUnit = Mathf.Lerp(a.embersPerUnit, b.embersPerUnit, t),
                impactSparks = Mathf.Lerp(a.impactSparks, b.impactSparks, t),
                eyeSize = Mathf.Lerp(a.eyeSize, b.eyeSize, t),
                impactScale = Mathf.Lerp(a.impactScale, b.impactScale, t),
            };
        }
    }

    /// <summary>
    /// All of Heat Vision's visuals between the eye and the target: the eye
    /// glow and flash that anticipate the shot, the layered beam (glow, flame
    /// flow, core and heat haze), embers and sparks, and the fade-out where
    /// the beam's tail flies toward the target while it thins to nothing.
    /// The ability only says what is happening (charging, firing, released);
    /// all timing of the looks lives here.
    ///
    /// The beam layers are plain quads created at runtime and kept at the
    /// scene root, so the player's squash-and-stretch never skews them.
    /// </summary>
    public class HeatVisionBeamRenderer : MonoBehaviour
    {
        private enum State { Hidden, Charging, Firing, Fading }

        [Header("Materials")]
        [SerializeField] private Material beamMaterial;
        [SerializeField] private Material hazeMaterial;

        [Header("Particles (emitted from script, world space)")]
        [SerializeField] private ParticleSystem emberParticles;
        [SerializeField] private ParticleSystem sparkParticles;

        [Header("Variations")]
        [SerializeField] private HeatVisionBeamProfile tap = new HeatVisionBeamProfile
        {
            coreHalfWidth = 0.065f, flameHalfWidth = 0.2f, glowHalfWidth = 0.42f, flameStrength = 0.45f,
            turbulence = 0.6f, flowSpeed = 6f, brightness = 1f, hazeStrength = 0.5f,
            embersPerUnit = 2f, impactSparks = 25f, eyeSize = 0.75f, impactScale = 0.75f,
        };
        [SerializeField] private HeatVisionBeamProfile sustain = new HeatVisionBeamProfile
        {
            coreHalfWidth = 0.1f, flameHalfWidth = 0.46f, glowHalfWidth = 0.75f, flameStrength = 0.85f,
            turbulence = 0.9f, flowSpeed = 6f, brightness = 1f, hazeStrength = 1f,
            embersPerUnit = 5f, impactSparks = 55f, eyeSize = 0.85f, impactScale = 1f,
        };
        [SerializeField] private HeatVisionBeamProfile powered = new HeatVisionBeamProfile
        {
            coreHalfWidth = 0.19f, flameHalfWidth = 0.85f, glowHalfWidth = 1.3f, flameStrength = 1f,
            turbulence = 1.3f, flowSpeed = 9f, brightness = 1.25f, hazeStrength = 1.7f,
            embersPerUnit = 12f, impactSparks = 120f, eyeSize = 1.2f, impactScale = 1.6f,
        };
        [Tooltip("Seconds to grow from one variation into the next.")]
        [SerializeField] private float variationRampDuration = 0.22f;

        [Header("Anticipation flash")]
        [Tooltip("Radius of the eye flare at its peak, in world units.")]
        [SerializeField] private float chargeFlashSize = 2.3f;
        [Tooltip("Brightness of the flare's peak (1 matches the flash used elsewhere).")]
        [SerializeField] private float chargeFlashIntensity = 1.4f;
        [Tooltip("How long the flare takes to die down after the beam has projected.")]
        [SerializeField] private float flashLingerDuration = 0.14f;

        [Header("Projection")]
        [Tooltip("Extra thickness on the first instant of the beam, settling over the duration below.")]
        [SerializeField] private float projectionPunch = 0.6f;
        [SerializeField] private float projectionPunchDuration = 0.09f;

        [Header("Fade-out")]
        [SerializeField] private float fadeDuration = 0.12f;

        [Header("Sorting (Default layer)")]
        [SerializeField] private int glowSortingOrder = 2;
        [SerializeField] private int flameSortingOrder = 3;
        [SerializeField] private int coreSortingOrder = 4;
        [SerializeField] private int eyeSortingOrder = 7;
        [Tooltip("The haze samples the screen, so it lives on the camera sorting layer, above the big distortion sprite.")]
        [SerializeField] private string hazeSortingLayer = "CameraSortingLayer";
        [SerializeField] private int hazeSortingOrder = 1;

        private static readonly int LayerId = Shader.PropertyToID("_Layer");
        private static readonly int LengthId = Shader.PropertyToID("_Length");
        private static readonly int OffsetId = Shader.PropertyToID("_Offset");
        private static readonly int HalfWidthId = Shader.PropertyToID("_HalfWidth");
        private static readonly int CoreHalfId = Shader.PropertyToID("_CoreHalf");
        private static readonly int FlameHalfId = Shader.PropertyToID("_FlameHalf");
        private static readonly int FlameStrengthId = Shader.PropertyToID("_FlameStrength");
        private static readonly int TurbulenceId = Shader.PropertyToID("_Turbulence");
        private static readonly int FlowSpeedId = Shader.PropertyToID("_FlowSpeed");
        private static readonly int BrightnessId = Shader.PropertyToID("_Brightness");
        private static readonly int HazeStrengthId = Shader.PropertyToID("_HazeStrength");
        private static readonly int AlphaId = Shader.PropertyToID("_Alpha");
        private static readonly int GlowId = Shader.PropertyToID("_Glow");
        private static readonly int FlashId = Shader.PropertyToID("_Flash");

        public float FadeDuration => fadeDuration;

        /// <summary>Impact starburst scale for the look currently on screen.</summary>
        public float ImpactScale => Evaluate(level).impactScale;

        private Mesh quad;
        private MeshRenderer glowQuad, flameQuad, coreQuad, hazeQuad, eyeQuad;
        private MaterialPropertyBlock block;

        private State state;
        private Vector2 origin;
        private Vector2 direction = Vector2.right;
        private float length;
        private bool hasContact;
        private float chargeProgress;
        private float level;
        private float targetLevel;
        private float beamAge;
        private float fadeAge;
        private float poweredFlashRemaining;
        private float emberDebt;
        private float sparkDebt;

        private void Awake()
        {
            block = new MaterialPropertyBlock();
            quad = CreateQuad();
            glowQuad = CreateLayer("Glow", beamMaterial, "Default", glowSortingOrder);
            flameQuad = CreateLayer("Flames", beamMaterial, "Default", flameSortingOrder);
            coreQuad = CreateLayer("Core", beamMaterial, "Default", coreSortingOrder);
            hazeQuad = CreateLayer("Haze", hazeMaterial, hazeSortingLayer, hazeSortingOrder);
            eyeQuad = CreateLayer("EyeGlow", beamMaterial, "Default", eyeSortingOrder);
            Hide();
        }

        private void OnDisable()
        {
            if (quad != null)
            {
                Hide();
            }
        }

        private void OnDestroy()
        {
            DestroyLayer(glowQuad);
            DestroyLayer(flameQuad);
            DestroyLayer(coreQuad);
            DestroyLayer(hazeQuad);
            DestroyLayer(eyeQuad);
            Destroy(quad);
        }

        /// <summary>
        /// Anticipation: call every frame before the beam fires, with
        /// <paramref name="progress"/> running 0 to 1. A large star flash snaps
        /// on at the eye almost at once, holds, and swells to its peak just as
        /// the beam is due.
        /// </summary>
        public void ShowCharge(Vector2 eye, Vector2 dir, float progress)
        {
            if (state != State.Charging)
            {
                Hide();
                state = State.Charging;
            }
            origin = eye;
            direction = dir;
            chargeProgress = Mathf.Clamp01(progress);
        }

        /// <summary>
        /// Call every frame the beam is firing. The first call projects it
        /// instantly at full length.
        /// </summary>
        public void ShowBeam(Vector2 beamOrigin, Vector2 dir, float beamLength, HeatVisionVariation variation, bool contact)
        {
            origin = beamOrigin;
            direction = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector2.right;
            length = Mathf.Max(0f, beamLength);
            hasContact = contact;
            targetLevel = (int)variation;

            if (state != State.Firing)
            {
                state = State.Firing;
                level = targetLevel;
                beamAge = 0f;
                emberDebt = 0f;
                sparkDebt = 0f;
                poweredFlashRemaining = 0f;
                EmitMuzzleSparks(10);
            }
        }

        /// <summary>Starts the fade-out from wherever the beam currently is.</summary>
        public void Release()
        {
            if (state == State.Firing)
            {
                state = State.Fading;
                fadeAge = 0f;
            }
            else if (state == State.Charging)
            {
                Hide();
            }
        }

        public void Hide()
        {
            state = State.Hidden;
            SetEnabled(glowQuad, false);
            SetEnabled(flameQuad, false);
            SetEnabled(coreQuad, false);
            SetEnabled(hazeQuad, false);
            SetEnabled(eyeQuad, false);
        }

        private void LateUpdate()
        {
            switch (state)
            {
                case State.Charging:
                    DrawCharge();
                    break;
                case State.Firing:
                    DrawFiring();
                    break;
                case State.Fading:
                    DrawFade();
                    break;
            }
        }

        private void DrawCharge()
        {
            // Snaps on right after the trigger, so it reads as a warning, then
            // swells over the last stretch into the shot.
            float snap = Mathf.SmoothStep(0f, 1f, chargeProgress / 0.2f);
            float swell = Mathf.SmoothStep(0f, 1f, (chargeProgress - 0.55f) / 0.45f);
            float size = chargeFlashSize * (0.45f + 0.35f * snap + 0.2f * swell);
            float brightness = snap * Mathf.Lerp(1f, chargeFlashIntensity, swell);
            DrawEye(size, brightness, brightness, 1f);
        }

        private void DrawFiring()
        {
            float previousLevel = level;
            float rate = variationRampDuration > 0f ? Time.deltaTime / variationRampDuration : 2f;
            level = Mathf.MoveTowards(level, targetLevel, rate);

            // A second flare marks the moment the beam surges into Powered.
            if (previousLevel <= 1f && level > 1f)
            {
                poweredFlashRemaining = 0.22f;
                EmitMuzzleSparks(28);
            }
            poweredFlashRemaining = Mathf.Max(0f, poweredFlashRemaining - Time.deltaTime);

            HeatVisionBeamProfile profile = Evaluate(level);
            float punchLeft = projectionPunchDuration > 0f ? Mathf.Clamp01(1f - beamAge / projectionPunchDuration) : 0f;
            float widthScale = 1f + projectionPunch * punchLeft;
            float flash = Mathf.Max(punchLeft, poweredFlashRemaining / 0.22f);

            DrawBeam(profile, 0f, widthScale, 1f);
            // The anticipation flare settles into the beam instead of vanishing
            // the instant it projects.
            float linger = flashLingerDuration > 0f ? Mathf.Clamp01(1f - beamAge / flashLingerDuration) : 0f;
            float eyeSize = Mathf.Lerp(profile.eyeSize * (1f + 0.8f * flash), chargeFlashSize, linger * linger);
            float eyeFlash = Mathf.Max(flash, linger * chargeFlashIntensity);
            DrawEye(eyeSize, Mathf.Lerp(0.85f, chargeFlashIntensity, linger), eyeFlash, 1f);
            EmitAlongBeam(profile);
            beamAge += Time.deltaTime;
        }

        private void DrawFade()
        {
            fadeAge += Time.deltaTime;
            float t = fadeDuration > 0f ? fadeAge / fadeDuration : 1f;
            if (t >= 1f)
            {
                Hide();
                return;
            }

            // Length: the tail accelerates toward the target. Thickness: it
            // narrows the whole way, reaching nothing at the same moment.
            float tail = length * t * t;
            float widthScale = Mathf.Pow(1f - t, 0.8f);
            HeatVisionBeamProfile profile = Evaluate(level);
            DrawBeam(profile, tail, widthScale, Mathf.Clamp01((1f - t) * 2f));
            DrawEye(profile.eyeSize * (1f - 0.5f * t), 0.85f * (1f - t), 0f, 1f);
        }

        private HeatVisionBeamProfile Evaluate(float value)
        {
            return value <= 1f
                ? HeatVisionBeamProfile.Lerp(tap, sustain, value)
                : HeatVisionBeamProfile.Lerp(sustain, powered, value - 1f);
        }

        private void DrawBeam(HeatVisionBeamProfile p, float tail, float widthScale, float alpha)
        {
            float visible = length - tail;
            float glowHalf = p.glowHalfWidth * widthScale;
            float flameHalf = p.flameHalfWidth * widthScale;
            float coreHalf = p.coreHalfWidth * widthScale;
            // The flame tongues and core rim reach past their nominal widths.
            DrawSegment(glowQuad, 0f, p, tail, visible, glowHalf, coreHalf, flameHalf, alpha);
            DrawSegment(flameQuad, 1f, p, tail, visible, flameHalf * 1.35f, coreHalf, flameHalf, alpha);
            DrawSegment(coreQuad, 2f, p, tail, visible, coreHalf * 2.8f, coreHalf, flameHalf, alpha);
            DrawSegment(hazeQuad, 0f, p, tail, visible, flameHalf * 2f + 0.15f, coreHalf, flameHalf, alpha);
        }

        private void DrawSegment(MeshRenderer layer, float layerIndex, HeatVisionBeamProfile p, float tail, float visible,
            float halfWidth, float coreHalf, float flameHalf, float alpha)
        {
            if (layer == null || visible <= 0.01f || halfWidth <= 0.001f)
            {
                SetEnabled(layer, false);
                return;
            }

            float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            layer.transform.SetPositionAndRotation(origin + direction * tail, Quaternion.Euler(0f, 0f, angle));
            layer.transform.localScale = new Vector3(visible, halfWidth * 2f, 1f);

            block.Clear();
            block.SetFloat(LayerId, layerIndex);
            block.SetFloat(LengthId, visible);
            block.SetFloat(OffsetId, tail);
            block.SetFloat(HalfWidthId, halfWidth);
            block.SetFloat(CoreHalfId, coreHalf);
            block.SetFloat(FlameHalfId, flameHalf);
            block.SetFloat(FlameStrengthId, p.flameStrength);
            block.SetFloat(TurbulenceId, p.turbulence);
            block.SetFloat(FlowSpeedId, p.flowSpeed);
            block.SetFloat(BrightnessId, p.brightness);
            block.SetFloat(HazeStrengthId, p.hazeStrength);
            block.SetFloat(AlphaId, alpha);
            layer.SetPropertyBlock(block);
            SetEnabled(layer, true);
        }

        private void DrawEye(float size, float glow, float flash, float alpha)
        {
            if (eyeQuad == null)
            {
                return;
            }

            // The quad's pivot is the middle of its left edge.
            float diameter = size * 2f;
            eyeQuad.transform.SetPositionAndRotation(origin - Vector2.right * size, Quaternion.identity);
            eyeQuad.transform.localScale = new Vector3(diameter, diameter, 1f);

            block.Clear();
            block.SetFloat(LayerId, 3f);
            block.SetFloat(GlowId, glow);
            block.SetFloat(FlashId, flash);
            block.SetFloat(AlphaId, alpha);
            eyeQuad.SetPropertyBlock(block);
            SetEnabled(eyeQuad, true);
        }

        private void EmitAlongBeam(HeatVisionBeamProfile p)
        {
            Vector2 side = new Vector2(-direction.y, direction.x);

            if (emberParticles != null)
            {
                emberDebt += p.embersPerUnit * length * Time.deltaTime;
                for (; emberDebt >= 1f; emberDebt -= 1f)
                {
                    float sign = Random.value < 0.5f ? -1f : 1f;
                    Vector2 position = origin + direction * (Random.value * length)
                                       + side * (sign * p.flameHalfWidth * Random.Range(0.2f, 0.9f));
                    Vector2 velocity = direction * Random.Range(0.6f, 3.5f)
                                       + side * (sign * Random.Range(0.2f, 1.3f))
                                       + Vector2.up * Random.Range(0f, 0.7f);
                    Emit(emberParticles, position, velocity, Random.Range(0.06f, 0.14f), Random.Range(0.25f, 0.6f));
                }
            }

            if (sparkParticles != null && hasContact)
            {
                Vector2 contact = origin + direction * length;
                sparkDebt += p.impactSparks * Time.deltaTime;
                for (; sparkDebt >= 1f; sparkDebt -= 1f)
                {
                    Vector2 away = Quaternion.Euler(0f, 0f, Random.Range(-85f, 85f)) * -direction;
                    Emit(sparkParticles, contact, away * Random.Range(4f, 11f), Random.Range(0.05f, 0.11f), Random.Range(0.12f, 0.32f));
                }
            }
        }

        private void EmitMuzzleSparks(int count)
        {
            if (sparkParticles == null)
            {
                return;
            }
            for (int i = 0; i < count; i++)
            {
                Vector2 heading = Quaternion.Euler(0f, 0f, Random.Range(-70f, 70f)) * direction;
                Emit(sparkParticles, origin, heading * Random.Range(3f, 9f), Random.Range(0.05f, 0.1f), Random.Range(0.1f, 0.25f));
            }
        }

        private static void Emit(ParticleSystem system, Vector2 position, Vector2 velocity, float size, float lifetime)
        {
            var emit = new ParticleSystem.EmitParams
            {
                position = position,
                velocity = velocity,
                startSize = size,
                startLifetime = lifetime,
            };
            system.Emit(emit, 1);
        }

        private MeshRenderer CreateLayer(string layerName, Material material, string sortingLayer, int sortingOrder)
        {
            if (material == null)
            {
                return null;
            }

            var go = new GameObject("HeatVisionBeam " + layerName);
            go.AddComponent<MeshFilter>().sharedMesh = quad;
            var meshRenderer = go.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = material;
            meshRenderer.sortingLayerName = sortingLayer;
            meshRenderer.sortingOrder = sortingOrder;
            meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            return meshRenderer;
        }

        private static void DestroyLayer(MeshRenderer layer)
        {
            if (layer != null)
            {
                Destroy(layer.gameObject);
            }
        }

        private static void SetEnabled(MeshRenderer layer, bool value)
        {
            if (layer != null)
            {
                layer.enabled = value;
            }
        }

        /// <summary>Unit-long quad pivoted on the middle of its left (near) edge.</summary>
        private static Mesh CreateQuad()
        {
            var mesh = new Mesh { name = "HeatVisionBeamQuad" };
            mesh.vertices = new[]
            {
                new Vector3(0f, -0.5f), new Vector3(1f, -0.5f), new Vector3(0f, 0.5f), new Vector3(1f, 0.5f),
            };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
