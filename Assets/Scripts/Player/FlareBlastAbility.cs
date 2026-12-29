using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using HeroFangame.Camera;
using HeroFangame.Core;
using HeroFangame.Enemy;
using HeroFangame.Interactables;
using HeroFangame.UI;

namespace HeroFangame.Player
{
    /// <summary>
    /// Flare Blast (A / left trigger). Spends a full Grit meter and plays, in
    /// order: the inner charge (game paused, world darkened, camera zoomed in),
    /// the outer blast, and the transition into the enhanced form, which
    /// starts once the full burst ends and runs alongside the aftershock. The
    /// form then lasts until the meter has drained back to 0. The moment the
    /// blast is released it hits everything inside its outermost ring, once.
    /// The form's stat and skill changes are not implemented yet.
    /// FlareBlastVfx does the drawing; this class owns the timeline and the hit.
    /// </summary>
    [RequireComponent(typeof(PlayerInputHandler))]
    [RequireComponent(typeof(PlayerController))]
    [RequireComponent(typeof(GritGauge))]
    [RequireComponent(typeof(FlareBlastVfx))]
    public class FlareBlastAbility : MonoBehaviour
    {
        // Longest step one frame may advance the timeline, so a hitch can't
        // skip a beat of it.
        private const float MaxStep = 0.05f;

        [Header("Inner Charge (game paused)")]
        [SerializeField] private float chargeDuration = 1.5f;
        [Tooltip("How dark the world gets behind the player.")]
        [SerializeField, Range(0f, 1f)] private float darkness = 0.82f;
        [SerializeField] private float darkenTime = 0.25f;
        [Tooltip("Camera size during the charge, as a share of the normal size.")]
        [SerializeField, Range(0.4f, 1f)] private float zoom = 0.78f;
        [SerializeField] private float zoomInTime = 0.45f;
        [Tooltip("Screen rumble in world units, at the start and end of the charge.")]
        [SerializeField] private Vector2 rumble = new Vector2(0.03f, 0.13f);

        [Header("Outer Blast")]
        [SerializeField] private float blastDuration = 1f;
        [SerializeField] private float zoomOutTime = 0.3f;
        [SerializeField] private float shakeDuration = 0.6f;
        [SerializeField] private float shakeAmplitude = 0.65f;
        [SerializeField] private float blastHapticDuration = 0.6f;

        [Header("Area Damage")]
        [SerializeField] private LayerMask hittableLayers = (1 << 9) | (1 << 10);
        [Tooltip("The same as a regular punch. Frozen targets take their usual bonus on top.")]
        [SerializeField] private int blastDamage = 1;
        [Tooltip("Push on enemies, outward from the blast.")]
        [SerializeField] private float knockbackForce = 8f;
        [Tooltip("How far crates, which have no physics body to push, slide outward.")]
        [SerializeField] private float crateKnockbackDistance = 1.5f;
        [Tooltip("Freeze on impact. Long enough for the hit targets to be seen, " +
                 "still white, once the release flash has cleared.")]
        [SerializeField] private float blastHitStopDuration = 0.25f;

        [Header("Enhanced Form")]
        [Tooltip("Point of the blast, as a share of its length, where the transition starts. " +
                 "At 0.6 the full burst gives way to the aftershock.")]
        [SerializeField, Range(0f, 1f)] private float transitionStart = 0.6f;
        [SerializeField] private float transitionDuration = 0.6f;
        [Tooltip("Seconds the Grit meter takes to drain from full to empty.")]
        [SerializeField] private float enhancedDuration = 10f;
        [SerializeField] private Color enhancedColor = Color.black;

        private PlayerInputHandler input;
        private PlayerController controller;
        private GritGauge grit;
        private FlareBlastVfx vfx;
        private SpriteRenderer spriteRenderer;
        private FlashEffect flash;
        private Color baselineColor;
        private int baselineSortingOrder;

        private Coroutine sequence;
        private UnityEngine.Camera cam;
        private CameraShake shake;
        private float restSize;
        private bool paused;

        /// <summary>True from the button press until the form has started.</summary>
        public bool IsBlasting { get; private set; }

        public bool IsEnhanced { get; private set; }

        private void Awake()
        {
            input = GetComponent<PlayerInputHandler>();
            controller = GetComponent<PlayerController>();
            grit = GetComponent<GritGauge>();
            vfx = GetComponent<FlareBlastVfx>();
            spriteRenderer = GetComponent<SpriteRenderer>();
            flash = GetComponent<FlashEffect>();
            if (spriteRenderer != null)
            {
                baselineColor = spriteRenderer.color;
                baselineSortingOrder = spriteRenderer.sortingOrder;
            }
        }

        private void OnEnable()
        {
            input.OnFlareBlast += HandleFlareBlast;
            grit.OnDrained += ExitEnhancedForm;
        }

        private void OnDisable()
        {
            input.OnFlareBlast -= HandleFlareBlast;
            grit.OnDrained -= ExitEnhancedForm;
            AbortSequence();
        }

        private void HandleFlareBlast()
        {
            // Same restrictions as the other abilities: not mid-Dash, not
            // while carrying, not while a beam or breath holds the player.
            if (controller.IsFlightMode || controller.IsGrabStance || controller.IsMovementLocked)
            {
                return;
            }

            if (IsBlasting || !grit.TryBeginDrain(enhancedDuration))
            {
                return;
            }

            // Spent now (nothing can refill it), but the form's timer only
            // starts once the form does.
            grit.DrainHeld = true;
            sequence = StartCoroutine(BlastSequence());
        }

        private IEnumerator BlastSequence()
        {
            IsBlasting = true;
            cam = UnityEngine.Camera.main;
            shake = CameraShake.GetOrCreate();
            restSize = cam != null ? cam.orthographicSize : 0f;

            // ---- Inner charge -----------------------------------------------
            SetPaused(true);
            SetPlayerInFront(true);
            Vector2 origin = transform.position;

            for (float t = 0f; t < chargeDuration; t += Step())
            {
                float u = t / chargeDuration;
                SetZoom(Mathf.SmoothStep(0f, 1f, t / Mathf.Min(zoomInTime, chargeDuration)), origin);
                vfx.SetDarkness(darkness * Mathf.Clamp01(t / darkenTime), CameraPosition());
                vfx.DrawCharge(u, Time.unscaledTime, origin);
                if (shake != null)
                {
                    shake.SetRumble(Mathf.Lerp(rumble.x, rumble.y, u));
                }
                Haptics.GetOrCreate()?.SetContinuous(true, Mathf.Lerp(0.2f, 0.8f, u), Mathf.Lerp(0.1f, 0.5f, u));
                yield return null;
            }

            // ---- Release ----------------------------------------------------
            StopRumble();
            SetPaused(false);
            vfx.HideCharge();
            origin = transform.position;
            vfx.LaunchDebris(origin);
            if (shake != null)
            {
                shake.Kick(shakeDuration, shakeAmplitude);
            }
            Haptics.GetOrCreate()?.Pulse(blastHapticDuration, 1f, 1f);
            TextPopupManager.Instance?.SpawnBurst(TextPopupManager.Category.FlareBlast, origin);
            // After the blast's own haptics, so a target's shorter pulse can't
            // take them over.
            StrikeArea(origin);

            // ---- Outer blast, overlapped by the form transition -------------
            float transitionAt = blastDuration * transitionStart;
            float end = Mathf.Max(blastDuration, transitionAt + transitionDuration);
            bool blastOver = false;
            float dt = 0f;
            for (float t = 0f; t < end; t += dt = Step())
            {
                if (t < blastDuration)
                {
                    SetZoom(1f - Mathf.SmoothStep(0f, 1f, t / zoomOutTime), origin);
                    vfx.SetDarkness(darkness * (1f - Mathf.Clamp01(t / darkenTime)), CameraPosition());
                    // The effect's timings are laid out over 1 s.
                    vfx.DrawBlast(t / blastDuration, dt, Time.unscaledTime, origin);
                    // Silhouetted against the flash, then back to normal.
                    SetBodyColor(Color.Lerp(Color.black, baselineColor, (t - 0.25f) / 0.35f));
                }
                else if (!blastOver)
                {
                    blastOver = true;
                    EndBlast(origin);
                }

                if (t >= transitionAt)
                {
                    float u = Mathf.Clamp01((t - transitionAt) / transitionDuration);
                    // In front of the aftershock until it has cleared.
                    vfx.SetFormAboveBlast(!blastOver);
                    vfx.DrawTransition(u, Time.unscaledTime, transform.position);
                    SetBodyColor(Color.Lerp(baselineColor, enhancedColor, (u - 0.1f) / 0.6f));
                }
                yield return null;
            }

            if (!blastOver)
            {
                EndBlast(origin);
            }
            EnterEnhancedForm();
            sequence = null;
        }

        private struct Victim
        {
            public Damageable target;
            public Vector2 away;
            public bool frozen;
            public bool explosive;
        }

        // The one-time hit on everything inside the blast's outermost ring.
        // Frozen targets are only broken out (or, if explosive, detonated):
        // no white flash and no knockback.
        private void StrikeArea(Vector2 center)
        {
            var victims = new List<Victim>();
            var seen = new HashSet<Damageable>();
            foreach (var found in Physics2D.OverlapCircleAll(center, FlareBlastVfx.BlastRadius, hittableLayers))
            {
                var target = found.GetComponentInParent<Damageable>();
                if (target == null || target.IsDead || !seen.Add(target))
                {
                    continue;
                }

                var victim = new Victim
                {
                    target = target,
                    away = ((Vector2)found.bounds.center - center).normalized,
                    frozen = target.GetComponent<IFreezable>()?.IsFrozen ?? false,
                    explosive = target.TryGetComponent<ExplosiveObject>(out _)
                };
                // Every frozen target is marked before any hit lands, because
                // one explosion can set off the next.
                if (victim.frozen)
                {
                    SuppressRecoil(target);
                }

                // Explosives go last, so their splash can't reach a target
                // before the blast itself has.
                victims.Insert(victim.explosive ? victims.Count : 0, victim);
            }

            if (victims.Count == 0)
            {
                return;
            }

            foreach (var victim in victims)
            {
                var target = victim.target;
                target.TakeDamage(blastDamage, new DamageInfo(gameObject, victim.away, knockbackForce));
                if (victim.frozen || victim.explosive)
                {
                    continue;
                }

                if (target.TryGetComponent<Rigidbody2D>(out var body))
                {
                    // Stopped first, so its wandering can't bend the push.
                    body.linearVelocity = Vector2.zero;
                    body.AddForce(victim.away * knockbackForce, ForceMode2D.Impulse);
                }
                else if (target.TryGetComponent<DestructibleObject>(out var crate))
                {
                    crate.Knockback(victim.away, crateKnockbackDistance);
                }

                if (!target.IsDead && target.TryGetComponent<HitSquashEffect>(out var squash))
                {
                    StartCoroutine(SquashAfterHitStop(squash, victim.away));
                }
            }

            HitStop.GetOrCreate().Trigger(blastHitStopDuration);
        }

        private static void SuppressRecoil(Damageable target)
        {
            if (target.TryGetComponent<DamageFlashAndDestroy>(out var flashOnHit))
            {
                flashOnHit.SuppressNextFlash();
            }
            if (target.TryGetComponent<EnemyRobot>(out var robot))
            {
                robot.SuppressNextBreakRecoil();
            }
            if (target.TryGetComponent<DestructibleObject>(out var crate))
            {
                crate.SuppressNextBreakRecoil();
            }
            if (target.TryGetComponent<ExplosiveObject>(out var explosive))
            {
                explosive.SuppressNextExplosionFlash();
            }
        }

        // The squash runs on unscaled time, so it is held back here to play
        // with the knockback rather than during the hit-stop.
        private static IEnumerator SquashAfterHitStop(HitSquashEffect squash, Vector2 direction)
        {
            yield return new WaitForSeconds(0.01f);
            if (squash != null)
            {
                squash.PlaySquash(direction);
            }
        }

        private void EndBlast(Vector2 origin)
        {
            vfx.HideBlast();
            vfx.SetDarkness(0f, CameraPosition());
            SetZoom(0f, origin);
            SetPlayerInFront(false);
        }

        private void EnterEnhancedForm()
        {
            IsBlasting = false;
            IsEnhanced = true;
            SetBodyColor(enhancedColor);
            vfx.SetFormAboveBlast(false);
            vfx.SetFormActive(true);
            grit.DrainHeld = false;
        }

        private void ExitEnhancedForm()
        {
            IsEnhanced = false;
            SetBodyColor(baselineColor);
            vfx.SetFormActive(false);
        }

        // Undoes everything the sequence holds, so disabling the player or
        // unloading the scene mid-blast can't leave the game paused or zoomed.
        private void AbortSequence()
        {
            if (sequence != null)
            {
                StopCoroutine(sequence);
                sequence = null;
            }

            if (IsBlasting)
            {
                IsBlasting = false;
                StopRumble();
                SetPaused(false);
                SetZoom(0f, transform.position);
                SetPlayerInFront(false);
                SetBodyColor(baselineColor);
                grit.DrainHeld = false;
            }

            if (vfx != null)
            {
                vfx.HideAll();
            }
        }

        private void SetPaused(bool pause)
        {
            if (paused == pause)
            {
                return;
            }
            paused = pause;
            input.Suppressed = pause;

            // Through HitStop so an overlapping hit-stop can't unpause us.
            var hitStop = pause ? HitStop.GetOrCreate() : HitStop.Instance;
            if (hitStop == null)
            {
                return;
            }
            if (pause)
            {
                hitStop.Hold();
            }
            else
            {
                hitStop.Release();
            }
        }

        // 0 is the normal view, 1 is zoomed in on the focus point.
        private void SetZoom(float amount, Vector2 focus)
        {
            if (cam == null)
            {
                return;
            }
            cam.orthographicSize = restSize * Mathf.Lerp(1f, zoom, amount);
            if (shake != null)
            {
                Vector3 toFocus = (Vector3)focus - shake.RestPosition;
                toFocus.z = 0f;
                shake.FocusOffset = toFocus * amount;
            }
        }

        private Vector3 CameraPosition()
        {
            return cam != null ? cam.transform.position : transform.position;
        }

        private void StopRumble()
        {
            if (shake != null)
            {
                shake.SetRumble(0f);
            }
            Haptics.Instance?.SetContinuous(false);
        }

        private void SetPlayerInFront(bool inFront)
        {
            if (spriteRenderer != null)
            {
                spriteRenderer.sortingOrder = inFront ? FlareBlastVfx.CinematicPlayerOrder : baselineSortingOrder;
            }
        }

        private static float Step()
        {
            return Mathf.Min(Time.unscaledDeltaTime, MaxStep);
        }

        private void SetBodyColor(Color color)
        {
            // Goes through FlashEffect when present, so a flash during the
            // form doesn't restore the wrong color afterwards.
            if (flash != null)
            {
                flash.SetBaseColor(color);
            }
            else if (spriteRenderer != null)
            {
                spriteRenderer.color = color;
            }
        }
    }
}
