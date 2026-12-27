using UnityEngine;

namespace HeroFangame.Camera
{
    /// <summary>
    /// Subtle, continuous Perlin-noise camera jitter. Driven two ways:
    /// SetShaking(bool) toggles a sustained shake tied to an ability being
    /// held (e.g. Heat Vision); Pulse(duration) fires a brief, self-clearing
    /// shake for a one-off impact (e.g. an enemy freezing solid), independent
    /// of and additive with the toggle. Lazily attaches itself to Camera.main
    /// on first use. Always computes its offset from a fixed base position
    /// captured once in Awake, so repeated enable/disable never compounds
    /// drift, and the camera returns exactly to its resting position once
    /// shaking stops.
    /// </summary>
    public class CameraShake : MonoBehaviour
    {
        public static CameraShake Instance { get; private set; }

        [SerializeField] private float amplitude = 0.06f;
        [SerializeField] private float frequency = 18f;
        [SerializeField] private float fadeTime = 0.05f;

        private Transform cam;
        private Vector3 basePosition;
        private bool shaking;
        private float shakingAmplitudeMultiplier = 1f;
        private float pulseTimeRemaining;
        private float pulseAmplitudeMultiplier = 1f;
        private float weight;
        private float seedX;
        private float seedY;

        // Cinematic channel: in world units and on unscaled time, so it works
        // while the game is paused. Adds to the shake above.
        private float rumbleAmplitude;
        private float kickAmplitude;
        private float kickDuration;
        private float kickRemaining;

        /// <summary>Moves the camera away from its resting position (cinematic zoom).</summary>
        public Vector3 FocusOffset { get; set; }

        /// <summary>The camera's resting position, without focus or shake.</summary>
        public Vector3 RestPosition => basePosition;

        /// <summary>Sustained rumble that keeps running while paused. 0 stops it.</summary>
        public void SetRumble(float amplitude)
        {
            rumbleAmplitude = amplitude;
        }

        /// <summary>One violent jolt that dies away over <paramref name="duration"/>.</summary>
        public void Kick(float duration, float amplitude)
        {
            kickDuration = Mathf.Max(0.01f, duration);
            kickRemaining = kickDuration;
            kickAmplitude = amplitude;
        }

        public static CameraShake GetOrCreate()
        {
            if (Instance != null)
            {
                return Instance;
            }

            var mainCam = UnityEngine.Camera.main;
            if (mainCam == null)
            {
                return null;
            }

            var existing = mainCam.GetComponent<CameraShake>();
            Instance = existing != null ? existing : mainCam.gameObject.AddComponent<CameraShake>();
            return Instance;
        }

        private void Awake()
        {
            Instance = this;
            cam = transform;
            basePosition = cam.localPosition;
            seedX = Random.Range(0f, 1000f);
            seedY = Random.Range(0f, 1000f);
        }

        public void SetShaking(bool active, float amplitudeMultiplier = 1f)
        {
            shaking = active;
            shakingAmplitudeMultiplier = amplitudeMultiplier;
        }

        /// <summary>
        /// Triggers a brief shake pulse of the given duration that clears
        /// itself, for a one-off impact rather than a sustained effect tied
        /// to an ability being held. Safe to call repeatedly; a new pulse
        /// only extends the shake if it would last longer than what's
        /// already remaining. <paramref name="amplitudeMultiplier"/> scales
        /// this pulse's strength relative to the base amplitude (1 = normal);
        /// it only takes effect when this pulse is the one extending/winning
        /// the current shake, and reverts to normal once the pulse ends.
        /// </summary>
        public void Pulse(float duration, float amplitudeMultiplier = 1f)
        {
            if (duration >= pulseTimeRemaining)
            {
                pulseAmplitudeMultiplier = amplitudeMultiplier;
            }
            pulseTimeRemaining = Mathf.Max(pulseTimeRemaining, duration);
        }

        private void LateUpdate()
        {
            if (pulseTimeRemaining > 0f)
            {
                pulseTimeRemaining -= Time.deltaTime;
                if (pulseTimeRemaining <= 0f)
                {
                    pulseAmplitudeMultiplier = 1f;
                }
            }

            float targetWeight = (shaking || pulseTimeRemaining > 0f) ? 1f : 0f;
            float rate = fadeTime > 0f ? Time.deltaTime / fadeTime : 1f;
            weight = Mathf.MoveTowards(weight, targetWeight, rate);

            Vector3 resting = basePosition + FocusOffset + CinematicOffset();

            if (weight <= 0f)
            {
                cam.localPosition = resting;
                return;
            }

            float t = Time.unscaledTime * frequency;
            float nx = (Mathf.PerlinNoise(seedX, t) - 0.5f) * 2f;
            float ny = (Mathf.PerlinNoise(seedY, t) - 0.5f) * 2f;

            float multiplier = pulseTimeRemaining > 0f ? pulseAmplitudeMultiplier : 1f;
            if (shaking)
            {
                multiplier = Mathf.Max(multiplier, shakingAmplitudeMultiplier);
            }
            float effectiveAmplitude = amplitude * multiplier;
            Vector3 offset = new Vector3(nx, ny, 0f) * (effectiveAmplitude * weight);
            cam.localPosition = resting + offset;
        }

        private Vector3 CinematicOffset()
        {
            float amount = rumbleAmplitude;
            if (kickRemaining > 0f)
            {
                float left = kickRemaining / kickDuration;
                amount += kickAmplitude * left * left;
                kickRemaining -= Time.unscaledDeltaTime;
            }
            if (amount <= 0f)
            {
                return Vector3.zero;
            }

            // Faster than the gameplay shake so it reads as a rumble.
            float t = Time.unscaledTime * frequency * 1.7f;
            float nx = (Mathf.PerlinNoise(seedY, t) - 0.5f) * 2f;
            float ny = (Mathf.PerlinNoise(t, seedX) - 0.5f) * 2f;
            return new Vector3(nx, ny, 0f) * amount;
        }
    }
}
