using System;
using UnityEngine;

namespace HeroFangame.Player
{
    /// <summary>
    /// Tunables for <see cref="FreezeBreathShape"/>. Exposed as a nested
    /// serializable block on FreezeBreathAbility so every value can be tweaked
    /// from the Inspector.
    /// </summary>
    [Serializable]
    public class FreezeBreathShapeSettings
    {
        [Header("Fan (thin line -> wide sector)")]
        [Tooltip("Half-angle of the fully-opened fan, in degrees (the 'Wide fan' end of the spread).")]
        [Range(5f, 60f)] public float maxHalfAngleDegrees = 24f;
        [Tooltip("Half-width of the fully-opened fan right at the player's mouth, in world units.")]
        public float mouthHalfWidth = 0.3f;
        [Tooltip("Half-angle of the breath at the very start (and end) of its life: the thin, sector-shaped line it opens from and collapses back into.")]
        [Range(0.2f, 6f)] public float thinHalfAngleDegrees = 1.2f;
        [Tooltip("Half-width of that thin line right at the player's mouth, in world units.")]
        public float thinMouthHalfWidth = 0.035f;
        [Tooltip("Seconds of continuous hold for the breath to open from the thin line into the full fan.")]
        public float spreadRampDuration = 0.3f;
        [Tooltip("Fan opening (0 = thin line, 1 = full fan) used by the hit test on the very first frame, so a quick tap still catches roughly what it always did. After that frame the hit area follows the visible fan exactly.")]
        [Range(0f, 1f)] public float tapHitSpread = 0.3f;

        [Header("Curvature (Up/Down aim bends the fan)")]
        [Tooltip("Resting bend of the fan tip, as a fraction of its reach, when aimed at the maximum up/down angle. Aiming up curls the breath upward, aiming down curls it downward.")]
        public float staticBendFraction = 0.12f;
        [Tooltip("Extra transient bend (fraction of reach) at full sweep speed. The tip lags behind the sweep like a whipped hose, then springs back.")]
        public float sweepLagFraction = 0.18f;
        [Tooltip("Hard cap on the bend (fraction of reach).")]
        public float maxBendFraction = 0.3f;
        [Tooltip("Spring stiffness (rad/s) pulling the bend toward its target.")]
        public float bendSpringFrequency = 9f;
        [Tooltip("Damping ratio of the bend spring. Below 1 the fan overshoots and wobbles back like a gas.")]
        [Range(0.1f, 1.5f)] public float bendSpringDamping = 0.35f;

        [Header("Wobble (visual only)")]
        [Tooltip("Resting lateral wave amplitude, as a fraction of the local fan half-width.")]
        public float baseWobble = 0.05f;
        [Tooltip("Extra wave amplitude (fraction of half-width) at full wobble energy.")]
        public float energyWobble = 0.12f;
        [Tooltip("How many wave crests fit along the breath.")]
        public float wobbleWaves = 1.6f;
        [Tooltip("Travelling speed of the wave, in radians per second.")]
        public float wobbleSpeed = 7f;
        [Tooltip("Seconds for wobble energy to die down once the aim stops moving.")]
        public float wobbleDecay = 0.9f;
    }

    /// <summary>
    /// Single source of truth for Freeze Breath's shape: a fan-shaped sector
    /// whose centerline can bend and whose width opens from a thin, straight
    /// sector-shaped line into a wide fan as the breath is held (and, driven
    /// by FreezeBreathConeEffect after release, collapses back into that line
    /// again). FreezeBreathAbility
    /// uses <see cref="Contains"/> for the real hit test and
    /// FreezeBreathConeEffect uses the very same width/bend functions to draw
    /// the gas, so what is drawn is what hits. The high-frequency wave
    /// (<see cref="Wobble"/>) is cosmetic only and deliberately small.
    /// </summary>
    public class FreezeBreathShape
    {
        public const float BendReferenceSweepSpeed = 180f;

        private readonly FreezeBreathShapeSettings settings;

        private float bendFraction;
        private float bendVelocity;
        private float wobbleEnergy;
        private float wavePhase;

        private Vector2 apex;
        private float cosA = 1f, sinA;
        private float facingSign = 1f;
        private float reach;
        private float spread;
        private float hitSpread;
        private float openTime;
        private float restBend;
        private bool firstFrame;
        private int lastUpdateFrame = -1;
        private readonly Vector2[] probes = new Vector2[8];

        public FreezeBreathShape(FreezeBreathShapeSettings settings)
        {
            this.settings = settings;
        }

        public Vector2 Apex => apex;
        public float Reach => reach;
        /// <summary>Visible opening: 0 = thin line, 1 = full fan.</summary>
        public float Spread => spread;
        public float FacingSign => facingSign;
        public float WobbleEnergy => wobbleEnergy;
        public float WavePhase => wavePhase;
        public float AimAngleDegrees => Mathf.Atan2(sinA, cosA) * Mathf.Rad2Deg;
        public FreezeBreathShapeSettings Settings => settings;

        /// <summary>
        /// Smooth 0-1 fan opening for a given time since the breath started:
        /// a gentle start (so the thin line reads as a line), easing out as
        /// the fan reaches its full width.
        /// </summary>
        public float SpreadForHoldTime(float holdSeconds)
        {
            float t = Mathf.Clamp01(holdSeconds / Mathf.Max(0.0001f, settings.spreadRampDuration));
            return Mathf.Lerp(t, t * t * (3f - 2f * t), 0.5f);
        }

        /// <summary>
        /// Updates geometry and advances the opening clock and the bend
        /// spring / wobble. Call once per firing frame. The fan opening is
        /// driven by time since <paramref name="newActivation"/>, starting as
        /// a thin line.
        /// </summary>
        /// <param name="elevationDegrees">Aim elevation, positive = up, regardless of facing.</param>
        /// <param name="angularVelocityDegrees">Rate of change of elevation (deg/s).</param>
        public void Update(Vector2 newApex, Vector2 aimDirection, float newReach,
            float elevationDegrees, float angularVelocityDegrees, bool newActivation, float deltaTime)
        {
            apex = newApex;
            Vector2 d = aimDirection.sqrMagnitude > 0.0001f ? aimDirection.normalized : Vector2.right;
            cosA = d.x;
            sinA = d.y;
            facingSign = d.x < 0f ? -1f : 1f;
            reach = Mathf.Max(0.01f, newReach);

            if (newActivation)
            {
                openTime = 0f;
            }
            else
            {
                openTime += deltaTime;
            }
            firstFrame = newActivation;
            ApplyOpening();

            float elevNorm = Mathf.Clamp(elevationDegrees / AbilityAimController.AngleCapDegrees, -1f, 1f);
            restBend = elevNorm * settings.staticBendFraction;

            if (newActivation)
            {
                bendFraction = restBend;
                bendVelocity = 0f;
                wobbleEnergy = 0.35f;
                wavePhase = 0f;
            }

            float sweep = Mathf.Clamp(angularVelocityDegrees / BendReferenceSweepSpeed, -1.5f, 1.5f);
            StepBend(restBend - sweep * settings.sweepLagFraction, sweep, deltaTime);
            lastUpdateFrame = Time.frameCount;
            FillProbes();
        }

        /// <summary>
        /// Keeps the breath alive on frames the ability did not call
        /// <see cref="Update"/> (the short pulse after a tap, and the
        /// release animation): the wave keeps travelling and the bend settles
        /// back to rest. While <paramref name="keepOpening"/> the fan keeps
        /// widening on its own clock. Does nothing on a frame Update already ran.
        /// </summary>
        public void Advance(float deltaTime, bool keepOpening, float openingSpeed = 1f)
        {
            if (lastUpdateFrame == Time.frameCount)
            {
                return;
            }
            lastUpdateFrame = Time.frameCount;
            firstFrame = false;
            if (keepOpening)
            {
                openTime += deltaTime * openingSpeed;
                ApplyOpening();
            }
            StepBend(restBend, 0f, deltaTime);
            FillProbes();
        }

        /// <summary>Forces the visible opening (used by the release collapse and by gizmos).</summary>
        public void SetSpread(float newSpread)
        {
            spread = Mathf.Clamp01(newSpread);
            hitSpread = spread;
            firstFrame = false;
        }

        private void ApplyOpening()
        {
            spread = SpreadForHoldTime(openTime);
            hitSpread = firstFrame ? Mathf.Max(spread, settings.tapHitSpread) : spread;
        }

        private void StepBend(float rawTarget, float sweep, float deltaTime)
        {
            float target = Mathf.Clamp(rawTarget, -settings.maxBendFraction, settings.maxBendFraction);

            // Semi-implicit spring, sub-stepped so a long frame can't blow it up.
            float remaining = Mathf.Min(deltaTime, 0.1f);
            float w = settings.bendSpringFrequency;
            float k = w * w;
            float c = 2f * settings.bendSpringDamping * w;
            while (remaining > 0f)
            {
                float h = Mathf.Min(remaining, 1f / 120f);
                bendVelocity += (k * (target - bendFraction) - c * bendVelocity) * h;
                bendFraction += bendVelocity * h;
                remaining -= h;
            }
            bendFraction = Mathf.Clamp(bendFraction, -settings.maxBendFraction * 1.15f, settings.maxBendFraction * 1.15f);

            float drive = Mathf.Clamp01(Mathf.Abs(sweep) + Mathf.Abs(bendVelocity) * 3f);
            float decay = 1f - Mathf.Exp(-deltaTime / Mathf.Max(0.0001f, settings.wobbleDecay));
            wobbleEnergy = Mathf.Max(Mathf.Lerp(wobbleEnergy, 0f, decay), drive);
            wavePhase += deltaTime * settings.wobbleSpeed * (1f + wobbleEnergy);
        }

        /// <summary>Visible half-width of the breath at distance x along the (bent) axis: always a sector, from the thin line to the wide fan.</summary>
        public float HalfWidth(float x)
        {
            return HalfWidthAt(x, spread);
        }

        private float HalfWidthAt(float x, float s)
        {
            float d = Mathf.Max(0f, x);
            float thin = settings.thinMouthHalfWidth + d * Mathf.Tan(settings.thinHalfAngleDegrees * Mathf.Deg2Rad);
            float fan = settings.mouthHalfWidth + d * Mathf.Tan(settings.maxHalfAngleDegrees * Mathf.Deg2Rad);
            return Mathf.Lerp(thin, fan, s);
        }

        /// <summary>Lateral offset of the fan's centerline at distance x, in the shape's own local space.</summary>
        public float CenterOffset(float x)
        {
            float t = Mathf.Clamp01(x / reach);
            return bendFraction * reach * facingSign * Mathf.Pow(t, 1.7f);
        }

        /// <summary>Cosmetic travelling wave added on top of <see cref="CenterOffset"/> (never used for hits).</summary>
        public float Wobble(float x)
        {
            float t = Mathf.Clamp01(x / reach);
            float amplitude = HalfWidth(x) * (settings.baseWobble + settings.energyWobble * wobbleEnergy);
            float envelope = Mathf.SmoothStep(0f, 1f, t * 4f);
            return Mathf.Sin(t * settings.wobbleWaves * Mathf.PI * 2f - wavePhase) * amplitude * envelope;
        }

        public Vector2 LocalToWorld(Vector2 local)
        {
            return new Vector2(apex.x + cosA * local.x - sinA * local.y, apex.y + sinA * local.x + cosA * local.y);
        }

        public Vector2 WorldToLocal(Vector2 world)
        {
            Vector2 p = world - apex;
            return new Vector2(cosA * p.x + sinA * p.y, -sinA * p.x + cosA * p.y);
        }

        /// <summary>World-space direction the gas is heading at distance x (follows the bend).</summary>
        public Vector2 HeadingAt(float x)
        {
            const float step = 0.1f;
            float slope = (CenterOffset(x + step) - CenterOffset(x - step)) / (2f * step);
            Vector2 local = new Vector2(1f, slope).normalized;
            return new Vector2(cosA * local.x - sinA * local.y, sinA * local.x + cosA * local.y);
        }

        /// <summary>Point inside the fan: u in [0,1] along its reach, v in [-1,1] across its local width.</summary>
        public Vector2 SampleWorld(float u, float v)
        {
            float x = u * reach;
            return LocalToWorld(new Vector2(x, CenterOffset(x) + v * HalfWidth(x)));
        }

        /// <summary>The real hit test: is this world point inside the bent fan?</summary>
        public bool Contains(Vector2 worldPoint)
        {
            Vector2 l = WorldToLocal(worldPoint);
            if (l.x < 0f || l.x > reach)
            {
                return false;
            }
            return Mathf.Abs(l.y - CenterOffset(l.x)) <= HalfWidthAt(l.x, hitSpread);
        }

        /// <summary>Points along the fan's centerline, handed to the overlap query for thin/small colliders.</summary>
        public Vector2[] Probes => probes;

        /// <summary>Radius around <see cref="Apex"/> that fully encloses the fan, for the broad-phase query.</summary>
        public float BroadPhaseRadius
        {
            get
            {
                float halfWidth = HalfWidthAt(reach, hitSpread) + Mathf.Abs(bendFraction) * reach;
                return Mathf.Sqrt(reach * reach + halfWidth * halfWidth) + 0.1f;
            }
        }

        private void FillProbes()
        {
            for (int i = 0; i < probes.Length; i++)
            {
                float x = reach * i / (probes.Length - 1);
                probes[i] = LocalToWorld(new Vector2(x, CenterOffset(x)));
            }
        }
    }
}
