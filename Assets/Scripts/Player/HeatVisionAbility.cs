using System.Collections;
using UnityEngine;
using HeroFangame.Combat;
using HeroFangame.Core;
using HeroFangame.Camera;
using HeroFangame.Interactables;
using HeroFangame.UI;
using BeamHitResult = HeroFangame.Combat.AttackUtility.BeamHitResult;

namespace HeroFangame.Player
{
    /// <summary>
    /// Long-range narrow attack, fired strictly horizontally (left or right,
    /// picked from the player's last horizontal facing — never up/down or
    /// diagonal) and far enough to reach across the screen from anywhere in
    /// the level. A press first plays a short anticipation (the eye glows and
    /// flashes), then the beam projects instantly with a piercing hit that
    /// damages and knocks back every enemy currently inside the beam's box,
    /// not just the closest. A quick tap ends there; continuing to hold turns
    /// it into a sustained beam that, held long enough, surges into a thicker,
    /// harder-hitting Powered beam. The sustained beam
    /// re-applies that same piercing damage + knockback to everyone
    /// currently inside the beam on every tick, drains Power (auto-cutting
    /// off at 0). Drives a beam visual, a smoke/fire impact effect (clipped
    /// to the single closest surface for visual accuracy), and a subtle
    /// continuous camera shake while firing.
    /// </summary>
    [RequireComponent(typeof(PlayerInputHandler))]
    [RequireComponent(typeof(PlayerController))]
    [RequireComponent(typeof(PowerGauge))]
    [RequireComponent(typeof(AbilityLock))]
    [RequireComponent(typeof(GritGauge))]
    public class HeatVisionAbility : MonoBehaviour
    {
        [Header("Beam Shape")]
        [SerializeField] private Vector2 beamSize = new Vector2(6f, 0.35f);
        [SerializeField] private float beamRange = 50f;
        [SerializeField] private float beamOffset = 0.6f;
        [SerializeField] private LayerMask hittableLayers;

        [Header("Damage")]
        [SerializeField] private int tapDamage = 3;
        [SerializeField] private int beamTickDamage = 1;
        [SerializeField] private float beamTickInterval = 0.1f;

        [Header("Knockback")]
        [SerializeField] private float knockbackForce = 6f;

        [Header("Haptics")]
        [Tooltip("Continuous rumble while the beam is firing (tap pulse or held), mirroring the continuous camera shake toggle.")]
        [SerializeField] private float beamHapticLowFrequency = 0.3f;
        [SerializeField] private float beamHapticHighFrequency = 0.5f;

        [Header("Power Cost")]
        [SerializeField] private float tapPowerCost = 10f;
        [SerializeField] private float holdPowerCostPerSecond = 30f;

        [Header("Visuals")]
        [Tooltip("Shortest time the beam stays out: the whole of a tap shot.")]
        [SerializeField] private float tapPulseDuration = 0.16f;
        [SerializeField] private HeatVisionBeamRenderer beamRenderer;
        [SerializeField] private HeatVisionImpactEffect impactEffect;
        [Tooltip("Heat-haze distortion sprite, dynamically instantiated at the player's position when the beam starts and destroyed the instant it stops (lighter than keeping a disabled instance parented under the player).")]
        [SerializeField] private GameObject distortionEffectPrefab;

        [Header("Anticipation")]
        [Tooltip("Eye glow and flash before the beam projects, while the key stays held.")]
        [SerializeField] private float anticipationDuration = 0.24f;
        [Tooltip("Faster build used when the key has already been let go (a tap).")]
        [SerializeField] private float tapAnticipationDuration = 0.2f;

        [Header("Powered (maximum output)")]
        [Tooltip("Seconds of continuous beam before Sustain surges into Powered.")]
        [SerializeField] private float poweredAfterSeconds = 2f;
        [Tooltip("Hitbox thickness multiplier while Powered.")]
        [SerializeField] private float poweredThicknessMultiplier = 1.8f;
        [Tooltip("Damage per tick while Powered (replaces Beam Tick Damage). Power drain is unchanged.")]
        [SerializeField] private int poweredTickDamage = 2;
        [SerializeField] private float poweredShakeMultiplier = 1.8f;
        [SerializeField] private float poweredHapticMultiplier = 1.6f;
        [Tooltip("Pitch of the beam loop and aim-sweep sounds at full Powered, relative to normal.")]
        [SerializeField] private float poweredPitchMultiplier = 1.3f;
        [Tooltip("Seconds for that pitch to climb, linearly, from normal to full.")]
        [SerializeField] private float poweredPitchRiseDuration = 1f;

        [Header("Audio")]
        [SerializeField] private AudioSource beamAudioSource;
        [Tooltip("Second looping layer of the Loop/Main Group (ASF_WEAPON_Lightsaber_Idle02_Loop), played and pitch-wobbled in lockstep with beamAudioSource.")]
        [SerializeField] private AudioSource beamAudioSourceLayer2;
        [Tooltip("One-shot source for the Feedback (hit) groups, at normal speed.")]
        [SerializeField] private AudioSource oneShotAudioSource;
        [Tooltip("One-shot source for the Introductory group only. A source has one pitch for everything sounding on it, so each playback speed needs its own.")]
        [SerializeField] private AudioSource introAudioSource;
        [Tooltip("One-shot source for the Ending (release) group only, at its own playback speed.")]
        [SerializeField] private AudioSource releaseAudioSource;
        [Tooltip("One-shot source for the Loop maneuver (aim sweep) groups only. Separate because a pitch change affects everything already sounding on a source, and only these rise in pitch while Powered.")]
        [SerializeField] private AudioSource sweepAudioSource;
        [SerializeField] private float pitchWobbleSpeed = 6f;
        [SerializeField] private float pitchWobbleAmplitude = 0.1f;
        [Tooltip("Playback speed multiplier for the Introductory one-shot group -- doubled so the opening bass-drop/whoosh lands faster.")]
        [SerializeField] private float introEndingPlaybackSpeed = 2f;
        [Tooltip("Playback speed multiplier for the Ending (release) one-shot group's 3 stages -- its natural ~4.1s total timeline (stage 1's length, plus half of stage 2's, plus stage 3's own length) divided by this gives its actual playtime; 3.28x compresses it to ~1.25s.")]
        [SerializeField] private float endingPlaybackSpeed = 3.28f;
        [Tooltip("Relative volume multiplier for Loop maneuver-group one-shots versus the Loop Main Group's own AudioSource volume (assumed 1.0) -- boosted so a maneuver burst cuts through the main loop's pitch-wobble instead of getting buried under it.")]
        [SerializeField] private float maneuverGroupVolumeScale = 1.5f;
        [Tooltip("Relative volume multiplier for Feedback (Enemies/Destructibles) group one-shots versus the Loop Main Group's own AudioSource volume (assumed 1.0). Left at 1.0 (original) -- an earlier 1.25x boost was tried and then reverted.")]
        [SerializeField] private float feedbackGroupVolumeScale = 1f;
        [Tooltip("Duration of the smooth volume fade-out applied to the Introductory one-shot, Loop Main Group (both layers), and any still-sounding Loop maneuver one-shot when the beam is released -- replaces an instant cutoff with a quick decline so release doesn't sound like an abrupt audio pop. Independent of the Ending sequence's own pacing (introEndingPlaybackSpeed) -- the two just run concurrently.")]
        [SerializeField] private float releaseFadeOutDuration = 0.5f;

        [Header("Audio - Introductory (on press)")]
        [SerializeField] private AudioClip introClipA;
        [SerializeField] private AudioClip introClipB;

        [Header("Audio - Loop Maneuver Groups (one-shot, on aim sweep)")]
        [SerializeField] private AudioClip[] maneuverGroup1Clips;
        [SerializeField] private AudioClip[] maneuverGroup2Clips;
        [SerializeField] private AudioClip[] maneuverGroup3Clips;

        [Header("Audio - Ending (on release)")]
        [SerializeField] private AudioClip endingStage1ClipA;
        [SerializeField] private AudioClip endingStage1ClipB;
        [SerializeField] private AudioClip endingStage2ClipA;
        [SerializeField] private AudioClip endingStage2ClipB;
        [SerializeField] private AudioClip endingStage2ClipC;
        [SerializeField] private AudioClip endingStage3Clip;

        [Header("Audio - Feedback (Enemies/Destructibles, on hit)")]
        [SerializeField] private AudioClip[] feedbackGroup1Clips;
        [SerializeField] private AudioClip[] feedbackGroup2Clips;
        [SerializeField] private AudioClip[] feedbackGroup3Clips;

        [Header("Aim")]
        [SerializeField] private float aimSweepSpeedDegreesPerSecond = 180f;
        [SerializeField] private float aimSweepAccelerationDegreesPerSecondSquared = 720f;

        private PlayerInputHandler input;
        private PlayerController controller;
        private PowerGauge power;
        private AbilityLock abilityLock;
        private CameraShake cameraShake;
        private AbilityAimController aimController;
        private GritGauge grit;

        // True while the current key press can still earn Grit: one credit per
        // press however long it's held, and none for a press made while the
        // enhanced form is draining the meter.
        private bool gritCreditAvailable;

        private enum Phase { Idle, Anticipating, Firing }

        private Phase phase;
        private float phaseTime;
        private bool wasKeyHeld;
        private bool releasedSinceFire;
        private Vector2 aimDirection = Vector2.right;
        private float tickTimer;
        private bool isBeamActive;
        private GameObject distortionEffectInstance;
        private TextPopupHandle textPopupHandle;

        private AudioPitchWobble pitchWobble;
        private float pitchMultiplier = 1f;
        private float sweepAudioSourceBaseVolume = 1f;
        private int lastManeuverGroupIndex = -1;
        private int lastFeedbackGroupIndex = -1;

        /// <summary>
        /// True once the current activation's PlayIntroSequence has fully
        /// finished playing (including introClipB). Currently unused for
        /// gating any Stop logic (release now always fades out rather than
        /// branching on this), but kept set so a future re-enable of
        /// PlayEndingSequence can again gate on "did the intro finish" the
        /// same way it originally did.
        /// </summary>
        private bool introSequenceFinished;

        /// <summary>
        /// Handle of the currently-running PlayIntroSequence coroutine (null
        /// once it has finished), so StopBeamVisuals can cancel it outright
        /// on release instead of letting it keep firing intro clips into the
        /// fade-out below.
        /// </summary>
        private Coroutine introCoroutine;

        /// <summary>
        /// Handle of the currently-running release fade-out (null once it
        /// has finished), so a fresh activation that starts mid-fade -- or a
        /// second release that re-enters StopBeamVisuals -- can cancel the
        /// old fade outright instead of letting two fades fight over the
        /// same AudioSources' volumes.
        /// </summary>
        private Coroutine releaseFadeOutCoroutine;

        /// <summary>
        /// Original inspector-configured volumes of the two faded
        /// AudioSources, captured once in Awake -- the release fade drives
        /// each source's volume down to 0 and leaves it there, so every
        /// fresh activation must restore this base value before playing
        /// again rather than starting back up silent. The hit, intro and
        /// release one-shot sources are NOT included -- see FadeOutOnRelease.
        /// </summary>
        private float beamAudioSourceBaseVolume = 1f;
        private float beamAudioSourceLayer2BaseVolume = 1f;

        /// <summary>
        /// -1 = Down held, 0 = neither/both held, 1 = Up held. Tracked every
        /// frame unconditionally (not just while the beam is active) so that
        /// if the player is already holding a direction the instant Heat
        /// Vision activates, that pre-existing hold doesn't register as a
        /// fresh "new sweep" edge on the activation frame.
        /// </summary>
        private int lastManeuverDirState;

        private void Awake()
        {
            input = GetComponent<PlayerInputHandler>();
            controller = GetComponent<PlayerController>();
            power = GetComponent<PowerGauge>();
            grit = GetComponent<GritGauge>();
            abilityLock = GetComponent<AbilityLock>();
            if (abilityLock == null)
            {
                abilityLock = gameObject.AddComponent<AbilityLock>();
            }
            aimController = new AbilityAimController(aimSweepSpeedDegreesPerSecond, aimSweepAccelerationDegreesPerSecondSquared);
            pitchWobble = new AudioPitchWobble(pitchWobbleSpeed, pitchWobbleAmplitude);

            if (beamAudioSource != null) beamAudioSourceBaseVolume = beamAudioSource.volume;
            if (beamAudioSourceLayer2 != null) beamAudioSourceLayer2BaseVolume = beamAudioSourceLayer2.volume;
            if (sweepAudioSource != null) sweepAudioSourceBaseVolume = sweepAudioSource.volume;
        }

        private void Update()
        {
            UpdateManeuverEdgeDetection();

            if (input.HeatVisionPressed)
            {
                gritCreditAvailable = !grit.IsDraining;
            }

            if (controller.IsFlightMode || controller.IsGrabStance)
            {
                StopHeatVision();
                wasKeyHeld = false;
                return;
            }

            bool rawHeld = input.HeatVisionHeld;
            // Keep ownership until the shot is finished, even after the key is
            // let go, so Freeze Breath can't start on top of a pending or
            // brief tap shot.
            bool ownsLock = abilityLock.CanActivate(this, rawHeld || phase != Phase.Idle);
            bool isHeld = rawHeld && ownsLock;
            bool freshPress = isHeld && !wasKeyHeld;
            wasKeyHeld = isHeld;

            switch (phase)
            {
                case Phase.Idle:
                    // Not gated on a fresh press: a key held through an empty
                    // gauge fires again once a full tap cost has regenerated.
                    if (isHeld)
                    {
                        TryBeginAnticipation();
                    }
                    break;
                case Phase.Anticipating:
                    UpdateAnticipation(isHeld);
                    break;
                case Phase.Firing:
                    UpdateFiring(isHeld, freshPress);
                    break;
            }
        }

        private void TryBeginAnticipation()
        {
            if (!power.TrySpend(tapPowerCost))
            {
                return;
            }

            phase = Phase.Anticipating;
            phaseTime = 0f;
            releasedSinceFire = false;
            aimDirection = GetBeamDirection(isNewActivation: true);
            controller.LockMovement(this);
            beamRenderer?.ShowCharge(BeamOrigin(aimDirection), aimDirection, 0f);
        }

        private void UpdateAnticipation(bool isHeld)
        {
            phaseTime += Time.deltaTime;
            float duration = isHeld ? anticipationDuration : tapAnticipationDuration;
            if (phaseTime >= duration)
            {
                Fire(isHeld);
                return;
            }
            beamRenderer?.ShowCharge(BeamOrigin(aimDirection), aimDirection, phaseTime / duration);
        }

        /// <summary>The instant of projection: the beam appears and lands its opening hit.</summary>
        private void Fire(bool isHeld)
        {
            phase = Phase.Firing;
            phaseTime = 0f;
            releasedSinceFire = !isHeld;
            tickTimer = beamTickInterval;

            // Re-aimed here so the auto-aim matches where targets are now,
            // not where they were when the eye started glowing.
            aimDirection = GetBeamDirection(isNewActivation: true);
            var hit = Probe(BeamOrigin(aimDirection), aimDirection, out bool hitScreenEdge, out float maxDistance);

            ApplyBeamDamageAndKnockback(BeamOrigin(aimDirection), aimDirection, maxDistance, tapDamage, applyKnockback: true);
            ActivateBeamVisual(BeamOrigin(aimDirection), aimDirection, hit, hitScreenEdge);
            SetCameraShake(true);
        }

        private void UpdateFiring(bool isHeld, bool freshPress)
        {
            phaseTime += Time.deltaTime;
            if (!isHeld)
            {
                releasedSinceFire = true;
            }

            if (releasedSinceFire)
            {
                if (freshPress)
                {
                    // Re-tapped before the last shot finished: cut to the next one.
                    StopHeatVision();
                    TryBeginAnticipation();
                }
                else if (phaseTime >= tapPulseDuration)
                {
                    StopHeatVision();
                }
                else
                {
                    ResolveBeamFrame(doDamageTick: false);
                }
                return;
            }

            // Sustained beam. Resolve aim/visuals every frame so they stay in
            // sync with player input, but only apply damage + knockback to
            // everyone in the beam on the tick cadence.
            float drained = power.DrainOverTime(holdPowerCostPerSecond);

            // Nothing drains on a zero-length frame (HitStop, e.g. from an
            // explosive this beam just destroyed), so also check the gauge
            // itself -- otherwise the beam would cut out and re-fire as a new
            // tap, losing the player's aim and facing.
            if (drained <= 0f && power.Current <= 0f)
            {
                StopHeatVision();
                return;
            }

            tickTimer -= Time.deltaTime;
            bool doDamageTick = tickTimer <= 0f;
            if (doDamageTick)
            {
                tickTimer = beamTickInterval;
            }
            aimDirection = GetBeamDirection(isNewActivation: false);
            ResolveBeamFrame(doDamageTick);
        }

        private HeatVisionVariation CurrentVariation
        {
            get
            {
                if (releasedSinceFire || phaseTime < tapPulseDuration)
                {
                    return HeatVisionVariation.Tap;
                }
                return phaseTime >= poweredAfterSeconds ? HeatVisionVariation.Powered : HeatVisionVariation.Sustain;
            }
        }

        private bool IsPowered => CurrentVariation == HeatVisionVariation.Powered;

        private float CurrentBeamThickness => IsPowered ? beamSize.y * poweredThicknessMultiplier : beamSize.y;

        private Vector2 BeamOrigin(Vector2 dir) => (Vector2)transform.position + dir * beamOffset;

        /// <summary>Ends whatever stage Heat Vision is in and returns to idle.</summary>
        private void StopHeatVision()
        {
            if (phase == Phase.Anticipating)
            {
                beamRenderer?.Hide();
                controller.UnlockMovement(this);
            }
            phase = Phase.Idle;
            StopBeamVisuals();
        }
        private BeamHitResult Probe(Vector2 origin, Vector2 dir, out bool hitScreenEdge, out float maxDistance)
        {
            // Never let the beam reach past the edge of the camera's
            // current view — enemies further along the level haven't
            // scrolled into frame yet and shouldn't be hittable before the
            // player can even see them.
            float screenEdgeDistance = CameraViewBounds.GetDistanceToEdge(origin.x, dir.x);
            maxDistance = Mathf.Min(beamRange, screenEdgeDistance);
            float thickness = CurrentBeamThickness;
            var result = AttackUtility.BoxCastSinglePeek(origin, new Vector2(thickness, thickness), dir, maxDistance, hittableLayers);

            // True only when nothing was actually hit AND the beam's reach
            // was cut short specifically by the screen edge (not merely by
            // its own beamRange running out) — lets callers show a scorch
            // impact right at the boundary instead of the beam just
            // vanishing into nothing.
            hitScreenEdge = !result.DidHit && screenEdgeDistance < beamRange;
            return result;
        }

        /// <summary>
        /// Damages and knocks back every enemy currently inside the beam's
        /// full box (origin to maxDistance along dir) in one pass, instead
        /// of only the single closest target — lets the beam pierce through
        /// and hit multiple enemies lined up along its path, and lets a
        /// sweeping beam damage/push each enemy it currently touches every
        /// tick rather than just the first one it ever made contact with.
        /// </summary>
        private void ApplyBeamDamageAndKnockback(Vector2 origin, Vector2 dir, float maxDistance, int damage, bool applyKnockback)
        {
            Vector2 center = origin + dir * (maxDistance * 0.5f);
            Vector2 size = new Vector2(maxDistance, CurrentBeamThickness);
            float angle = Vector2.SignedAngle(Vector2.right, dir);
            var hits = AttackUtility.OverlapBoxAndDamage(center, size, angle, hittableLayers, damage, gameObject, dir, applyKnockback ? knockbackForce : 0f, out int hitCount);

            // Explosives get their own dedicated sound (shared project-wide,
            // played from ExplosiveObject.Explode itself) instead of the
            // generic Enemies/Destructible feedback group below -- only
            // trigger that group if at least one struck target isn't an
            // ExplosiveObject, so a beam pass that hits only explosive(s)
            // doesn't double up both sounds at once.
            bool hasNonExplosiveHit = false;
            for (int i = 0; i < hitCount; i++)
            {
                if (gritCreditAvailable && hits[i].GetComponentInParent<Damageable>() != null)
                {
                    gritCreditAvailable = false;
                    grit.AddActionGrit();
                }
                hits[i].GetComponentInParent<HitSquashEffect>()?.PlaySquash(dir);
                if (hits[i].GetComponentInParent<ExplosiveObject>() == null)
                {
                    hasNonExplosiveHit = true;
                }
            }

            if (hitCount > 0 && hasNonExplosiveHit)
            {
                PlayFeedbackGroup();
            }
        }

        /// <summary>
        /// Heat Vision fires along the player's horizontal Facing. On
        /// activation, it auto-aims at the closest on-screen target inside
        /// the +/-AngleCapDegrees cone (falling back to horizontal if none
        /// exists); while held, Up/Down arrow keys tilt it further via
        /// <see cref="aimController"/> (see AbilityAimController for the
        /// exact aim rules).
        /// </summary>
        private Vector2 GetBeamDirection(bool isNewActivation)
        {
            float initialAngle = 0f;
            if (isNewActivation)
            {
                float horizontalSign = controller.HorizontalFacing.x < 0f ? -1f : 1f;
                float maxDistance = Mathf.Min(beamRange, CameraViewBounds.GetDistanceToEdge(transform.position.x, horizontalSign));
                initialAngle = AbilityAimController.FindAutoAimAngleDegrees(transform.position, controller.HorizontalFacing, maxDistance, hittableLayers);
            }
            return aimController.Resolve(isNewActivation, initialAngle, input.MoveInput, controller.HorizontalFacing, Time.deltaTime);
        }

        private void ResolveBeamFrame(bool doDamageTick)
        {
            Vector2 origin = BeamOrigin(aimDirection);
            var hit = Probe(origin, aimDirection, out bool hitScreenEdge, out float maxDistance);

            ActivateBeamVisual(origin, aimDirection, hit, hitScreenEdge);
            SetCameraShake(true);

            if (doDamageTick)
            {
                int damage = IsPowered ? poweredTickDamage : beamTickDamage;
                ApplyBeamDamageAndKnockback(origin, aimDirection, maxDistance, damage, applyKnockback: true);
            }
        }
        private void ActivateBeamVisual(Vector2 origin, Vector2 dir, BeamHitResult hit, bool hitScreenEdge)
        {
            if (!isBeamActive)
            {
                // A fresh activation always wins over a still-running
                // release fade from a previous activation (e.g. a quick
                // retap) -- cancel it and restore every faded source back
                // to its base volume before playing again, so the new
                // activation never starts out partway faded/silent.
                if (releaseFadeOutCoroutine != null)
                {
                    StopCoroutine(releaseFadeOutCoroutine);
                    releaseFadeOutCoroutine = null;
                }
                if (beamAudioSource != null) beamAudioSource.volume = beamAudioSourceBaseVolume;
                if (beamAudioSourceLayer2 != null) beamAudioSourceLayer2.volume = beamAudioSourceLayer2BaseVolume;
                if (sweepAudioSource != null)
                {
                    // Cut any sweep still fading from the last beam, so it
                    // doesn't jump back to full volume.
                    sweepAudioSource.Stop();
                    sweepAudioSource.volume = sweepAudioSourceBaseVolume;
                }
                ResetPitch();

                beamAudioSource?.Play();
                beamAudioSourceLayer2?.Play();
                pitchWobble.Restart();
                introCoroutine = StartCoroutine(PlayIntroSequence());
                if (distortionEffectPrefab != null && distortionEffectInstance == null)
                {
                    distortionEffectInstance = Instantiate(distortionEffectPrefab, transform.position, Quaternion.identity);
                }
                textPopupHandle = TextPopupManager.Instance?.BeginSustained(TextPopupManager.Category.HeatVision, transform.position);
            }
            isBeamActive = true;
            UpdatePoweredPitch();
            pitchWobble.Apply(beamAudioSource, beamAudioSourceLayer2, Time.deltaTime, pitchMultiplier);
            textPopupHandle?.UpdatePosition(transform.position);
            textPopupHandle?.Tick(Time.deltaTime, beamTickInterval);
            controller.LockMovement(this);
            beamRenderer?.ShowBeam(origin, dir, hit.Distance, CurrentVariation, hit.DidHit || hitScreenEdge);
            FullScreenAbilityEffect.Instance?.SetActive(FullScreenAbilityEffect.Kind.HeatVision, true);

            if (impactEffect != null)
            {
                if (hit.DidHit || hitScreenEdge)
                {
                    // hit.Point already equals the clamped screen-edge point
                    // when nothing was actually hit (AttackUtility falls
                    // back to origin + direction * maxDistance), so the same
                    // fire/burn/sparkle impact effect used for real contact
                    // doubles as a "hit the edge of the screen" scorch mark.
                    impactEffect.UpdateContact(hit.Point, dir, beamRenderer != null ? beamRenderer.ImpactScale : 1f);
                }
                else
                {
                    impactEffect.StopContact();
                }
            }
        }

        private void StopBeamVisuals()
        {
            if (!isBeamActive)
            {
                return;
            }

            isBeamActive = false;
            controller.UnlockMovement(this);
            textPopupHandle?.Release();
            textPopupHandle = null;
            beamRenderer?.Release();
            impactEffect?.FadeContact(beamRenderer != null ? beamRenderer.FadeDuration : 0f);
            if (distortionEffectInstance != null)
            {
                Destroy(distortionEffectInstance);
                distortionEffectInstance = null;
            }
            FullScreenAbilityEffect.Instance?.SetActive(FullScreenAbilityEffect.Kind.HeatVision, false);

            // Cancel the Introductory coroutine outright so no further
            // intro clips fire into the fade-out below, then fade the Loop
            // Main Group (both AudioSources) down to silence over
            // releaseFadeOutDuration instead of cutting it off instantly.
            // The hit and intro one-shot sources are deliberately NOT
            // touched here: each one-shot is left to finish naturally.
            if (introCoroutine != null)
            {
                StopCoroutine(introCoroutine);
                introCoroutine = null;
            }
            if (releaseFadeOutCoroutine != null)
            {
                StopCoroutine(releaseFadeOutCoroutine);
            }
            releaseFadeOutCoroutine = StartCoroutine(FadeOutOnRelease());

            // The Ending group starts immediately on release, on its own
            // releaseAudioSource -- which the fade above doesn't touch, so
            // its sequence plays out at full, unfaded volume instead of
            // being silenced/stopped partway through by a 0.5s timer.
            // Not tracked in a Coroutine field (same as PlayIntroSequence's
            // rationale) since it only ever calls PlayOneShot
            // (fire-and-forget); a fresh activation or a second release
            // overlapping it can't corrupt any shared state.
            StartCoroutine(PlayEndingSequence());

            SetCameraShake(false);
        }

        /// <summary>
        /// Fades beamAudioSource and beamAudioSourceLayer2 (the Loop Main
        /// Group) from their current volume down to 0 over
        /// releaseFadeOutDuration, in lockstep, then stops both -- these are
        /// the only sources that actually need an explicit fade+stop, since
        /// as loops they'd otherwise keep sounding forever. The sweep source
        /// is faded alongside them. The hit, intro and release sources are
        /// intentionally excluded: every sound on them is a one-shot that
        /// stops itself once its clip ends, and fading them would cut the
        /// Ending sequence off after just this fade's 0.5s.
        /// Volumes are left at 0 afterward; ActivateBeamVisual restores each
        /// source's base volume before the next activation plays again.
        /// </summary>
        private IEnumerator FadeOutOnRelease()
        {
            float sweepStartVolume = sweepAudioSource != null ? sweepAudioSource.volume : 0f;
            float beamStartVolume = beamAudioSource != null ? beamAudioSource.volume : 0f;
            float beamLayer2StartVolume = beamAudioSourceLayer2 != null ? beamAudioSourceLayer2.volume : 0f;

            float elapsed = 0f;
            while (elapsed < releaseFadeOutDuration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / releaseFadeOutDuration);
                if (beamAudioSource != null) beamAudioSource.volume = Mathf.Lerp(beamStartVolume, 0f, t);
                if (beamAudioSourceLayer2 != null) beamAudioSourceLayer2.volume = Mathf.Lerp(beamLayer2StartVolume, 0f, t);
                if (sweepAudioSource != null) sweepAudioSource.volume = Mathf.Lerp(sweepStartVolume, 0f, t);
                yield return null;
            }

            beamAudioSource?.Stop();
            beamAudioSourceLayer2?.Stop();
            sweepAudioSource?.Stop();
            // Only now that they are silent: resetting any earlier would be
            // heard as the fading sound dropping in pitch.
            ResetPitch();
            releaseFadeOutCoroutine = null;
        }

        /// <summary>
        /// Climbs linearly toward the Powered pitch while the beam is at full
        /// strength. Called once per beam frame.
        /// </summary>
        private void UpdatePoweredPitch()
        {
            float target = IsPowered ? poweredPitchMultiplier : 1f;
            float rate = poweredPitchRiseDuration > 0f
                ? Mathf.Abs(poweredPitchMultiplier - 1f) * Time.deltaTime / poweredPitchRiseDuration
                : float.PositiveInfinity;
            pitchMultiplier = Mathf.MoveTowards(pitchMultiplier, target, rate);
            if (sweepAudioSource != null) sweepAudioSource.pitch = pitchMultiplier;
        }

        private void ResetPitch()
        {
            pitchMultiplier = 1f;
            if (beamAudioSource != null) beamAudioSource.pitch = 1f;
            if (beamAudioSourceLayer2 != null) beamAudioSourceLayer2.pitch = 1f;
            if (sweepAudioSource != null) sweepAudioSource.pitch = 1f;
        }

        private void SetCameraShake(bool active)
        {
            if (cameraShake == null)
            {
                cameraShake = CameraShake.GetOrCreate();
            }
            bool surging = active && IsPowered;
            cameraShake?.SetShaking(active, surging ? poweredShakeMultiplier : 1f);
            float haptic = surging ? poweredHapticMultiplier : 1f;
            Haptics.GetOrCreate()?.SetContinuous(active, beamHapticLowFrequency * haptic, beamHapticHighFrequency * haptic);
        }

        /// <summary>
        /// Edge-detects a fresh Up/Down sweep input (idle-to-held, or a
        /// direction flip while still held) and fires a new maneuver layer
        /// group for it -- called every frame regardless of whether the beam
        /// is currently active, so the tracked direction never goes stale
        /// across frames the beam is off.
        /// </summary>
        private void UpdateManeuverEdgeDetection()
        {
            float y = input.MoveInput.y;
            int dirState = y > 0.5f ? 1 : (y < -0.5f ? -1 : 0);
            if (isBeamActive && dirState != 0 && dirState != lastManeuverDirState)
            {
                PlayManeuverGroup();
            }
            lastManeuverDirState = dirState;
        }

        /// <summary>
        /// One-shot "the player just pivoted the beam" burst -- randomly
        /// picks one of the three maneuver layer groups (never repeating the
        /// immediately previous one) and plays every clip in it
        /// simultaneously, boosted by maneuverGroupVolumeScale so it isn't
        /// buried under the Main Group's pitch-wobbling loop.
        /// </summary>
        private void PlayManeuverGroup()
        {
            int index;
            do
            {
                index = Random.Range(0, 3);
            }
            while (index == lastManeuverGroupIndex);
            lastManeuverGroupIndex = index;
            PlayAllOneShot(sweepAudioSource, pitchMultiplier, index == 0 ? maneuverGroup1Clips : index == 1 ? maneuverGroup2Clips : maneuverGroup3Clips, maneuverGroupVolumeScale);
        }

        /// <summary>
        /// One-shot "the beam just hit something" burst -- randomly picks
        /// one of the three Enemies/Destructible feedback groups (never
        /// repeating the immediately previous one) and plays every clip in
        /// it simultaneously.
        /// </summary>
        private void PlayFeedbackGroup()
        {
            int index;
            do
            {
                index = Random.Range(0, 3);
            }
            while (index == lastFeedbackGroupIndex);
            lastFeedbackGroupIndex = index;
            PlayAllOneShot(oneShotAudioSource, 1f, index == 0 ? feedbackGroup1Clips : index == 1 ? feedbackGroup2Clips : feedbackGroup3Clips, feedbackGroupVolumeScale);
        }

        /// <summary>
        /// Plays every clip in the array back-to-back on the given source in
        /// the same frame -- PlayOneShot natively mixes overlapping calls on
        /// one source, so this layers them with zero relative delay.
        /// </summary>
        private void PlayAllOneShot(AudioSource source, float pitch, AudioClip[] clips, float volumeScale)
        {
            if (clips == null || source == null)
            {
                return;
            }
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] != null)
                {
                    source.pitch = pitch;
                    source.PlayOneShot(clips[i], volumeScale);
                }
            }
        }

        /// <summary>
        /// Plays a single clip on introAudioSource at introEndingPlaybackSpeed
        /// -- used only by the Introductory sequence.
        /// </summary>
        private void PlayOneShotSped(AudioClip clip)
        {
            PlayOneShotAtSpeed(introAudioSource, clip, introEndingPlaybackSpeed);
        }

        /// <summary>
        /// Plays a single clip on a source at an arbitrary pitch multiplier --
        /// the general form PlayOneShotSped delegates to for the Introductory
        /// sequence's speed, and PlayEndingSequence uses for its own,
        /// separate endingPlaybackSpeed. An AudioSource's pitch applies to
        /// everything sounding on it, so a source must only ever be given one
        /// speed.
        /// </summary>
        private void PlayOneShotAtSpeed(AudioSource source, AudioClip clip, float speed)
        {
            if (clip == null || source == null)
            {
                return;
            }
            source.pitch = speed;
            source.PlayOneShot(clip);
        }

        /// <summary>
        /// Bass drop immediately, whoosh at its midpoint, both played at
        /// introEndingPlaybackSpeed so the whole intro lands faster. Sets
        /// introSequenceFinished once introClipB has been triggered, so
        /// StopBeamVisuals can tell a quick release ("short zap") apart from
        /// a release that comes after the intro has fully played out. Left
        /// to finish on its own timeline even if a new activation or release
        /// happens mid-sequence -- it only ever calls PlayOneShot
        /// (fire-and-forget), so overlapping with a later sequence can't
        /// corrupt shared state.
        /// </summary>
        private IEnumerator PlayIntroSequence()
        {
            introSequenceFinished = false;
            if (introClipA != null)
            {
                PlayOneShotSped(introClipA);
                yield return new WaitForSeconds(introClipA.length / introEndingPlaybackSpeed * 0.5f);
            }
            if (introClipB != null)
            {
                PlayOneShotSped(introClipB);
            }
            introSequenceFinished = true;
            introCoroutine = null;
        }

        /// <summary>
        /// Three-stage release sequence: stage 1 (metallic reverse + reverse
        /// sweep) immediately, stage 2 (bass drop + casting impact + whoosh
        /// hit) right after stage 1 finishes, stage 3 (magic curse fire) at
        /// stage 2's midpoint, all at endingPlaybackSpeed -- its own fixed
        /// multiplier, independent of the Introductory sequence's speed, so
        /// its natural ~4.1s total timeline compresses to ~1.25s instead.
        /// Started immediately on release, independent of
        /// releaseFadeOutDuration -- the two just happen to run
        /// concurrently, not in lockstep.
        /// </summary>
        private IEnumerator PlayEndingSequence()
        {
            PlayOneShotAtSpeed(releaseAudioSource, endingStage1ClipA, endingPlaybackSpeed);
            PlayOneShotAtSpeed(releaseAudioSource, endingStage1ClipB, endingPlaybackSpeed);
            yield return new WaitForSeconds(Mathf.Max(SafeLength(endingStage1ClipA), SafeLength(endingStage1ClipB)) / endingPlaybackSpeed);

            PlayOneShotAtSpeed(releaseAudioSource, endingStage2ClipA, endingPlaybackSpeed);
            PlayOneShotAtSpeed(releaseAudioSource, endingStage2ClipB, endingPlaybackSpeed);
            PlayOneShotAtSpeed(releaseAudioSource, endingStage2ClipC, endingPlaybackSpeed);
            float stage2Duration = Mathf.Max(SafeLength(endingStage2ClipA), SafeLength(endingStage2ClipB), SafeLength(endingStage2ClipC)) / endingPlaybackSpeed;
            yield return new WaitForSeconds(stage2Duration * 0.5f);

            PlayOneShotAtSpeed(releaseAudioSource, endingStage3Clip, endingPlaybackSpeed);
        }

        private static float SafeLength(AudioClip clip)
        {
            return clip != null ? clip.length : 0f;
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            Vector2 facing = Application.isPlaying && controller != null ? aimController.CurrentDirection(controller.HorizontalFacing) : Vector2.right;
            Vector2 origin = (Vector2)transform.position + facing * beamOffset;
            Vector2 end = origin + facing * beamRange;
            float angle = Vector2.SignedAngle(Vector2.right, facing);

            Gizmos.color = Color.cyan;
            Gizmos.matrix = Matrix4x4.TRS((origin + end) * 0.5f, Quaternion.Euler(0, 0, angle), Vector3.one);
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(beamRange, beamSize.y, 0f));
            Gizmos.color = Color.red;
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(beamRange, beamSize.y * poweredThicknessMultiplier, 0f));
        }
#endif
    }
}
