using System.Collections;
using UnityEngine;
using UnityEngine.Serialization;

namespace HeroFangame.Enemy
{
    /// <summary>
    /// Visual layer for an EnemyRobot's freeze exposure, added alongside
    /// (not replacing) EnemyRobot's existing instant sprite tint. Has two
    /// complementary modes:
    /// - SetChillLevel(t): called continuously (every Chase-state frame)
    ///   with exposure/threshold in [0,1]. Any exposure above zero snaps
    ///   the icy overlay straight to full opacity and starts the ambient
    ///   frost sparkle loop immediately (no fade-in ramp), so the enemy
    ///   visibly starts frosting over on the very first hit rather than
    ///   only at full freeze. Dropping back to zero exposure clears the
    ///   overlay and stops the sparkles just as instantly. No-ops while
    ///   solid-frozen (isLocked) so it never fights the discrete
    ///   transition below.
    /// - PlayFreezeIn()/PlayThaw(): discrete transition into/out of the
    ///   fully solid-frozen state. PlayFreezeIn() plays a one-shot burst of
    ///   frost puff particles and fades the overlay to full opacity over
    ///   iceFadeInDuration. PlayThaw() stops the ambient frost emission
    ///   (existing sparkles finish naturally) and fades the overlay back
    ///   out over iceFadeOutDuration.
    /// Purely additive — never touches EnemyRobot's own state machine or
    /// base sprite color.
    /// </summary>
    public class EnemyFreezeVisualEffect : MonoBehaviour
    {
        [SerializeField] private ParticleSystem freezeBurstParticles;
        [SerializeField] private ParticleSystem ambientFrostParticles;
        [SerializeField] private ParticleSystem iceShatterParticles;
        [SerializeField] private SpriteRenderer iceOverlayRenderer;
        [SerializeField] private Color iceOverlayColor = new Color(0.75f, 0.9f, 1f, 0.55f);
        [SerializeField] private float iceFadeInDuration = 0.25f;
        [SerializeField] private float iceFadeOutDuration = 0.4f;
        [SerializeField] private float iceShatterFadeOutDuration = 0.1f;
        [SerializeField] private float shatterFlashDuration = 0.06f;

        [Header("Audio")]
        [FormerlySerializedAs("iceBreakSounds")]
        [SerializeField] private AudioClip[] breakFreeFirstLayerClips;
        [SerializeField] private AudioClip breakFreeSecondLayerClip;
        [SerializeField] private float breakFreeVolumeScale = 1.25f;

        private Coroutine fadeRoutine;
        private WaitForSeconds shatterFlashWait;
        private bool isLocked;
        private bool isChilling;
        private int lastBreakFreeClipIndex = -1;

        private void Awake()
        {
            if (iceOverlayRenderer != null)
            {
                iceOverlayRenderer.color = new Color(iceOverlayColor.r, iceOverlayColor.g, iceOverlayColor.b, 0f);
                iceOverlayRenderer.gameObject.SetActive(false);
            }
            shatterFlashWait = new WaitForSeconds(shatterFlashDuration);
        }

        /// <summary>
        /// Syncs the frost visual to whether there is any exposure at all
        /// (t &gt; 0), snapping fully on/off rather than fading — the enemy
        /// should look instantly frosted the moment it's touched by Freeze
        /// Breath. Ignored while solid-frozen (between PlayFreezeIn() and
        /// PlayThaw()).
        /// </summary>
        public void SetChillLevel(float t)
        {
            if (isLocked)
            {
                return;
            }

            if (t <= 0f)
            {
                if (!isChilling)
                {
                    return;
                }
                isChilling = false;
                StopFadeRoutineIfRunning();
                ambientFrostParticles?.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                FreezeTargetAudioManager.GetOrCreate()?.NotifyChillEnded();
                if (iceOverlayRenderer != null)
                {
                    iceOverlayRenderer.color = new Color(iceOverlayColor.r, iceOverlayColor.g, iceOverlayColor.b, 0f);
                    iceOverlayRenderer.gameObject.SetActive(false);
                }
                return;
            }

            if (isChilling)
            {
                return;
            }

            isChilling = true;
            StopFadeRoutineIfRunning();
            ambientFrostParticles?.Play();
            FreezeTargetAudioManager.GetOrCreate()?.NotifyChillStarted();
            if (iceOverlayRenderer != null)
            {
                iceOverlayRenderer.gameObject.SetActive(true);
                iceOverlayRenderer.color = new Color(iceOverlayColor.r, iceOverlayColor.g, iceOverlayColor.b, iceOverlayColor.a);
            }
        }

        public void PlayFreezeIn()
        {
            if (isChilling)
            {
                // SetChillLevel's own t<=0 exit branch never fires on this
                // transition (Freeze() is always invoked from inside
                // AddFreezeExposure's "still building" branch, not an
                // exposure-loss branch), so the chilling refcount has to be
                // closed out here instead before the frozen refcount below
                // increments.
                isChilling = false;
                FreezeTargetAudioManager.GetOrCreate()?.NotifyChillEnded();
            }
            isLocked = true;

            freezeBurstParticles?.Play();
            ambientFrostParticles?.Play();

            if (iceOverlayRenderer != null)
            {
                iceOverlayRenderer.gameObject.SetActive(true);
                RestartFade(iceOverlayColor.a, iceFadeInDuration, deactivateAtEnd: false);
            }

            FreezeTargetAudioManager.GetOrCreate()?.NotifyTargetFrozen();
        }

        public void PlayThaw()
        {
            isLocked = false;

            ambientFrostParticles?.Stop(true, ParticleSystemStopBehavior.StopEmitting);

            if (iceOverlayRenderer != null)
            {
                RestartFade(0f, iceFadeOutDuration, deactivateAtEnd: true);
            }

            FreezeTargetAudioManager.GetOrCreate()?.NotifyTargetUnfrozen();
        }

        /// <summary>
        /// Discrete transition for a violent break-free (the player's hit
        /// shattering the ice), as opposed to PlayThaw()'s smooth melt used
        /// when Freeze Breath toggles a frozen target back off. Stops the
        /// ambient frost loop immediately, fires a one-shot explosive
        /// shatter burst, snaps the ice overlay to a bright white flash for
        /// an instant, then fades it away almost instantly
        /// (iceShatterFadeOutDuration) rather than the slow melt-fade.
        /// </summary>
        public void PlayShatter(bool playBreakFreeSound = true, bool flash = true)
        {
            isLocked = false;

            ambientFrostParticles?.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            iceShatterParticles?.Play();
            if (playBreakFreeSound)
            {
                PlayBreakFreeSound();
            }

            if (iceOverlayRenderer != null)
            {
                StopFadeRoutineIfRunning();
                iceOverlayRenderer.gameObject.SetActive(true);
                fadeRoutine = StartCoroutine(flash
                    ? ShatterFlashRoutine()
                    : FadeRoutine(0f, iceShatterFadeOutDuration, deactivateAtEnd: true));
            }

            // Target always leaves the Frozen state here regardless of
            // whether the Break Free sound itself played (e.g. frozen
            // ExplosiveObject explosions suppress the sound but still need
            // the Maintain Frozen refcount decremented).
            FreezeTargetAudioManager.GetOrCreate()?.NotifyTargetUnfrozen();
        }

        /// <summary>
        /// Picks a random first-layer Break Free clip, avoiding an immediate
        /// repeat of the last one played (mirrors PunchHitSound's
        /// no-immediate-repeat convention), always layered with a fixed
        /// second-layer clip played alongside it.
        ///
        /// PlayShatter() is reached from EnemyRobot.Land()/DestructibleObject.Land()
        /// right before those apply lethal throw self-damage, which can
        /// destroy this GameObject (after a short death-shrink animation)
        /// before a PlayOneShot on its own AudioSource would finish --
        /// audibly cutting the sound off. So, exactly like
        /// ExplosiveObject.PlayExplosionSound/ThrowImpactSound, each layer
        /// is played through its own disposable temp GameObject/AudioSource
        /// that outlives this one.
        /// </summary>
        private void PlayBreakFreeSound()
        {
            if (breakFreeFirstLayerClips != null && breakFreeFirstLayerClips.Length > 0)
            {
                int index;
                do
                {
                    index = Random.Range(0, breakFreeFirstLayerClips.Length);
                }
                while (breakFreeFirstLayerClips.Length > 1 && index == lastBreakFreeClipIndex);
                lastBreakFreeClipIndex = index;

                var clip = breakFreeFirstLayerClips[index];
                if (clip != null)
                {
                    PlayClip2D(clip, transform.position, breakFreeVolumeScale);
                }
            }

            if (breakFreeSecondLayerClip != null)
            {
                PlayClip2D(breakFreeSecondLayerClip, transform.position, breakFreeVolumeScale);
            }
        }

        /// <summary>
        /// Non-positional equivalent of AudioSource.PlayClipAtPoint -- see
        /// ExplosiveObject.PlayClip2D for the full rationale (PlayClipAtPoint
        /// defaults to full 3D spatialBlend, which this 2D game's camera
        /// distance attenuates to near-silence). Spawning a dedicated temp
        /// GameObject/AudioSource per clip also means this sound keeps
        /// playing even after the object that triggered it is destroyed.
        /// </summary>
        private static void PlayClip2D(AudioClip clip, Vector3 position, float volume)
        {
            var go = new GameObject("OneShotBreakFreeAudio");
            go.transform.position = position;
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.clip = clip;
            source.spatialBlend = 0f;
            source.volume = volume;
            source.Play();
            Destroy(go, clip.length);
        }

        /// <summary>
        /// Snaps the overlay to solid white for shatterFlashDuration before
        /// handing off to the normal fade-out, so the break-free moment
        /// reads as a punchy flash rather than quietly dissolving straight
        /// from the icy tint.
        /// </summary>
        private IEnumerator ShatterFlashRoutine()
        {
            iceOverlayRenderer.color = Color.white;
            yield return shatterFlashWait;
            fadeRoutine = StartCoroutine(FadeRoutine(0f, iceShatterFadeOutDuration, deactivateAtEnd: true));
        }

        private void StopFadeRoutineIfRunning()
        {
            if (fadeRoutine != null)
            {
                StopCoroutine(fadeRoutine);
                fadeRoutine = null;
            }
        }

        private void RestartFade(float targetAlpha, float duration, bool deactivateAtEnd)
        {
            if (fadeRoutine != null)
            {
                StopCoroutine(fadeRoutine);
            }
            fadeRoutine = StartCoroutine(FadeRoutine(targetAlpha, duration, deactivateAtEnd));
        }

        private IEnumerator FadeRoutine(float targetAlpha, float duration, bool deactivateAtEnd)
        {
            float startAlpha = iceOverlayRenderer.color.a;
            float t = 0f;
            while (t < duration)
            {
                t += Time.deltaTime;
                float a = Mathf.Lerp(startAlpha, targetAlpha, Mathf.Clamp01(t / duration));
                iceOverlayRenderer.color = new Color(iceOverlayColor.r, iceOverlayColor.g, iceOverlayColor.b, a);
                yield return null;
            }
            iceOverlayRenderer.color = new Color(iceOverlayColor.r, iceOverlayColor.g, iceOverlayColor.b, targetAlpha);
            if (deactivateAtEnd)
            {
                iceOverlayRenderer.gameObject.SetActive(false);
            }
            fadeRoutine = null;
        }
    }
}
