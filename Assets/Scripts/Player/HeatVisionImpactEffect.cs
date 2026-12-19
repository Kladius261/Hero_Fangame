using UnityEngine;

namespace HeroFangame.Player
{
    /// <summary>
    /// Fire/ember + smoke burst that follows the Heat Vision beam's current
    /// contact point, plus a spiky yellow-orange starburst sitting on top of
    /// it (the "sparkle"). Repositioned every frame while contact persists, but only
    /// (re)started on the frame contact begins so it doesn't restart (and
    /// flicker) every frame. While contact holds, the sparkle idles with a
    /// small pulsing scale so it reads as "alive" instead of a static
    /// decal. When contact ends, fire/smoke emission is stopped gracefully
    /// so already-alive particles finish their own lifetime/fade instead of
    /// vanishing instantly. The sparkle is hidden immediately when the beam
    /// moves off a surface, or shrinks away along with the beam's fade-out.
    /// </summary>
    public class HeatVisionImpactEffect : MonoBehaviour
    {
        [SerializeField] private ParticleSystem fireParticles;
        [SerializeField] private ParticleSystem smokeParticles;
        [SerializeField] private Transform sparkle;
        [SerializeField] private float sparkleBaseScale = 2.2f;
        [SerializeField] private float sparklePulseAmplitude = 0.15f;
        [SerializeField] private float sparklePulseSpeed = 14f;

        private bool isContacting;
        private float sparkleTime;
        private float sparkleScale;
        private float fadeRemaining;
        private float fadeDuration;
        private Vector3 fadePosition;

        public void UpdateContact(Vector2 point, Vector2 beamDirection, float scale = 1f)
        {
            transform.position = point;
            fadeRemaining = 0f;

            if (!isContacting)
            {
                isContacting = true;
                sparkleTime = 0f;
                if (fireParticles != null && !fireParticles.isPlaying)
                {
                    fireParticles.Play();
                }
                if (smokeParticles != null && !smokeParticles.isPlaying)
                {
                    smokeParticles.Play();
                }
                if (sparkle != null)
                {
                    sparkle.gameObject.SetActive(true);
                }
            }

            if (sparkle != null)
            {
                sparkleTime += Time.deltaTime;
                float pulse = 1f + Mathf.Sin(sparkleTime * sparklePulseSpeed) * sparklePulseAmplitude;
                sparkleScale = sparkleBaseScale * scale * pulse;
                sparkle.localScale = Vector3.one * sparkleScale;
            }
        }

        /// <summary>
        /// Ends contact as the beam fades out: emission stops now, while the
        /// sparkle shrinks away over <paramref name="duration"/> seconds.
        /// </summary>
        public void FadeContact(float duration)
        {
            if (!isContacting)
            {
                return;
            }
            isContacting = false;

            fireParticles?.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            smokeParticles?.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            fadeDuration = duration;
            fadeRemaining = duration;
            fadePosition = transform.position;
            if (duration <= 0f && sparkle != null)
            {
                sparkle.gameObject.SetActive(false);
            }
        }

        private void LateUpdate()
        {
            if (fadeRemaining <= 0f)
            {
                return;
            }

            // Held in place: the player is free to move again during the fade.
            transform.position = fadePosition;
            fadeRemaining -= Time.deltaTime;
            if (sparkle != null)
            {
                float left = Mathf.Clamp01(fadeRemaining / fadeDuration);
                sparkle.localScale = Vector3.one * (sparkleScale * left);
                if (fadeRemaining <= 0f)
                {
                    sparkle.gameObject.SetActive(false);
                }
            }
        }

        public void StopContact()
        {
            // A sparkle left over from a fade must not survive a new beam
            // that hasn't touched anything.
            if (fadeRemaining > 0f)
            {
                fadeRemaining = 0f;
                if (sparkle != null)
                {
                    sparkle.gameObject.SetActive(false);
                }
            }
            if (!isContacting)
            {
                return;
            }
            isContacting = false;

            fireParticles?.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            smokeParticles?.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (sparkle != null)
            {
                sparkle.gameObject.SetActive(false);
            }
        }
    }
}
