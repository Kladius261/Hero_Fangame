using System.Collections;
using UnityEngine;
using HeroFangame.Camera;
using HeroFangame.Combat;
using HeroFangame.Core;
using HeroFangame.Interactables;
using HeroFangame.UI;

namespace HeroFangame.Enemy
{
    /// <summary>
    /// Basic robot: Wander / Frozen / Dead / Grabbed / Thrown state machine.
    /// Ignores the player entirely and roams the level in random directions,
    /// changing heading every minWanderInterval-maxWanderInterval seconds and
    /// bouncing off walls/obstacles (reflecting off the contact normal,
    /// with a little jitter to avoid stable ping-pong loops at corners).
    /// It never reacts to the player, even when attacked or bumped into.
    /// It also accumulates Freeze Breath exposure (IFreezable), and shows
    /// a progressively intensifying frost visual as exposure rises even
    /// before freezing. Once exposure crosses freezeThreshold it freezes
    /// solid (stops moving, tints frost, pops back a short, fixed distance
    /// away from the player, and pulses a subtle camera shake) and takes
    /// bonus damage while frozen (IDamageModifier). A solid freeze has no
    /// auto-thaw timer: the robot stays frozen indefinitely until either
    /// (a) it takes any damage, which breaks the ice (dealing that hit's
    /// normal, frozen-bonus damage first), plays a shatter flash/VFX, pops
    /// the robot away from the player and pulses the camera by the same
    /// amount as the initial freeze, and frees it back into wandering
    /// (with a freshly-picked random direction), or (b) it is
    /// hit again by Freeze Breath, which frees it immediately instead of
    /// re-freezing it (Freeze Breath acts as a toggle on an already-frozen
    /// target). Any active freeze exposure (even below the freeze threshold)
    /// halts wander movement immediately, so the robot visibly stops in its
    /// tracks for as long as Freeze Breath is chilling it, resuming
    /// wandering once exposure decays back to zero. Briefly suspends
    /// wander movement after any hit (knockbackRecoveryTime) so an
    /// attack's physics knockback impulse can actually separate it from
    /// the player instead of being overwritten by wander steering on the
    /// very next physics step. Requires Damageable + DamageFlashAndDestroy
    /// on the same GameObject.
    ///
    /// Also grabbable/throwable (IGrabbable), mirroring DestructibleObject:
    /// while grabbed it's parented onto the player (collider disabled) same
    /// as any other grabbable; on throw it flies a fixed distance/duration
    /// like a destructible (using rb.position rather than transform.position
    /// to move the Rigidbody2D, consistent with the freeze knockback pop
    /// above) and, on landing, takes self-damage and deals the same
    /// Destructible-style outward AOE damage/knockback. Unlike a
    /// destructible prop, a thrown robot that survives the landing hit
    /// simply resumes wandering (with a freshly-picked direction) instead of
    /// staying put.
    /// </summary>
    [RequireComponent(typeof(Damageable))]
    [RequireComponent(typeof(Rigidbody2D))]
    public class EnemyRobot : MonoBehaviour, IFreezable, IDamageModifier, IGrabbable
    {
        private enum State { Wander, Frozen, Dead, Grabbed, Thrown }

        [Header("Wander")]
        [SerializeField] private Transform player;
        [SerializeField] private float wanderSpeed = 2.5f;
        [SerializeField] private float minWanderInterval = 1.0f;
        [SerializeField] private float maxWanderInterval = 3.5f;

        [Header("Knockback")]
        [SerializeField] private float knockbackRecoveryTime = 0.35f;

        [Header("Freeze")]
        [SerializeField] private float freezeThreshold = 25f;
        [SerializeField] private float frozenDamageMultiplier = 2f;
        [SerializeField] private Color frozenTint = new Color(0.6f, 0.85f, 1f);
        [SerializeField] private float freezeExposureDecayPerSecond = 10f;
        [SerializeField] private EnemyFreezeVisualEffect freezeVisual;
        [SerializeField] private float freezeKnockbackDistance = 0.4f;
        [SerializeField] private float freezeShakeDuration = 0.12f;
        [SerializeField] private float iceBreakHitStopDuration = 0.1f;
        [SerializeField] private float freezeHapticDuration = 0.15f;
        [SerializeField] private float freezeHapticLowFrequency = 0.8f;
        [SerializeField] private float freezeHapticHighFrequency = 0.2f;
        [SerializeField] private float iceBreakHapticDuration = 0.12f;
        [SerializeField] private float iceBreakHapticLowFrequency = 0.4f;
        [SerializeField] private float iceBreakHapticHighFrequency = 0.8f;

        [Header("Grab")]
        [SerializeField] private Vector3 grabLocalOffset = new Vector3(0f, 0.9f, 0f);

        [Header("Throw")]
        [SerializeField] private float throwDistance = 6f;
        [SerializeField] private float throwDuration = 0.25f;
        [SerializeField] private float throwImpactRadius = 2.5f;
        [SerializeField] private int throwSelfDamage = 3;
        [SerializeField] private int throwAoeDamage = 1;
        [SerializeField] private float throwAoeKnockbackForce = 8f;
        [SerializeField] private LayerMask throwAoeLayers;
        [SerializeField] private float throwImpactShakeDuration = 0.15f;
        [SerializeField] private float throwImpactShakeAmplitude = 1.75f;
        [SerializeField] private float throwImpactHitStopDuration = 0.08f;
        [SerializeField] private float throwImpactHapticDuration = 0.15f;
        [SerializeField] private float throwImpactHapticLowFrequency = 1f;
        [SerializeField] private float throwImpactHapticHighFrequency = 0.6f;
        [SerializeField] private GameObject dustParticlePrefab;
        [Tooltip("Vertical offset applied to the dust spawn point so it appears at the robot's feet rather than its center pivot.")]
        [SerializeField] private float dustSpawnHeightOffset = -0.5f;

        private Rigidbody2D rb;
        private SpriteRenderer spriteRenderer;
        private Damageable damageable;
        private HitSquashEffect squashEffect;
        private ThrowImpactSound throwImpactSound;
        private Collider2D col;

        private State state = State.Wander;
        private float freezeExposure;
        private Color baseColor;
        private float knockbackTimeRemaining;
        private Vector2 wanderDirection;
        private float wanderTimer;
        private Coroutine throwRoutine;
        private bool wasFrozenWhenGrabbed;
        private bool suppressNextFreezeBreakPopup;
        private bool suppressNextBreakRecoil;

        public bool IsFrozen => state == State.Frozen;
        public bool IsGrabbed => state == State.Grabbed;

        private void Awake()
        {
            rb = GetComponent<Rigidbody2D>();
            rb.gravityScale = 0f;
            // Flight's liftoff/Charge knockback (and simply being rammed at
            // Flight's 2x move speed) can push this rigidbody hard enough
            // against the arena's thin 1-unit-thick walls to tunnel straight
            // through them in a single physics step under Discrete detection
            // — the same tunneling risk the player's own rigidbody already
            // guards against while flying (see FlightAbility.EnterFlight).
            rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
            spriteRenderer = GetComponentInChildren<SpriteRenderer>();
            damageable = GetComponent<Damageable>();
            squashEffect = GetComponent<HitSquashEffect>();
            throwImpactSound = GetComponent<ThrowImpactSound>();
            col = GetComponent<Collider2D>();

            if (spriteRenderer != null)
            {
                baseColor = spriteRenderer.color;
            }

            if (player == null)
            {
                var playerObj = GameObject.FindGameObjectWithTag("Player");
                if (playerObj != null)
                {
                    player = playerObj.transform;
                }
            }

            PickNewWanderDirection();
            // Stagger the first direction change across enemies so a
            // scene full of them (all Awake()'d the same frame) doesn't
            // re-roll direction in visible lockstep.
            wanderTimer = Random.Range(0f, wanderTimer);
        }

        private void OnEnable()
        {
            damageable.OnDeath += HandleDeath;
            damageable.OnDamaged += HandleDamaged;
        }

        private void OnDisable()
        {
            damageable.OnDeath -= HandleDeath;
            damageable.OnDamaged -= HandleDamaged;
        }

        private void Update()
        {
            if (state == State.Dead || state == State.Grabbed || state == State.Thrown)
            {
                return;
            }

            if (state == State.Frozen)
            {
                // Solid-frozen has no auto-thaw timer: stays frozen until
                // damaged or hit again by Freeze Breath.
                return;
            }

            // Wander state: exposure decays when not actively being hit.
            if (freezeExposure > 0f)
            {
                freezeExposure = Mathf.Max(0f, freezeExposure - freezeExposureDecayPerSecond * Time.deltaTime);
            }

            freezeVisual?.SetChillLevel(freezeExposure / freezeThreshold);

            if (knockbackTimeRemaining > 0f)
            {
                knockbackTimeRemaining -= Time.deltaTime;
            }

            wanderTimer -= Time.deltaTime;
            if (wanderTimer <= 0f)
            {
                PickNewWanderDirection();
            }
        }

        private void FixedUpdate()
        {
            if (state != State.Wander)
            {
                rb.linearVelocity = Vector2.zero;
                return;
            }

            if (knockbackTimeRemaining > 0f)
            {
                // Currently reeling from a hit: leave the physics-driven
                // knockback velocity alone (it decays via linear damping)
                // instead of instantly overwriting it with wander movement,
                // so a knockback actually creates visible separation.
                return;
            }

            if (freezeExposure > 0f)
            {
                // Actively being chilled by Freeze Breath: hold still
                // instead of wandering. This makes any exposure visibly
                // halt the robot right away, not just once it fully
                // solidifies into the Frozen state.
                rb.linearVelocity = Vector2.zero;
                return;
            }

            rb.linearVelocity = wanderDirection * wanderSpeed;
        }

        /// <summary>
        /// Picks a fresh random heading and resets the wander timer to a
        /// random duration within [minWanderInterval, maxWanderInterval].
        /// Built from an angle rather than Random.insideUnitCircle to
        /// guarantee a unit-length result every time (insideUnitCircle can
        /// return a near-zero vector that normalizes to Vector2.zero).
        /// </summary>
        private void PickNewWanderDirection()
        {
            float angle = Random.Range(0f, Mathf.PI * 2f);
            wanderDirection = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            wanderTimer = Random.Range(minWanderInterval, maxWanderInterval);
        }

        /// <summary>
        /// Bounces off walls/obstacles/other enemies by reflecting the
        /// current wander direction off the contact normal, with a small
        /// random jitter so it doesn't settle into a stable ping-pong loop
        /// at corners or against another enemy. Never reacts to the
        /// player: a contact-normal reflect off the player's collider
        /// would, by construction, point away from them, which would read
        /// as evasive behavior even though nothing here is actually aware
        /// of the player. Bumping into the player still physically pushes
        /// both bodies via Unity's own collision solver, same as today.
        /// </summary>
        private void OnCollisionEnter2D(Collision2D collision)
        {
            if (state != State.Wander)
            {
                return;
            }

            if (collision.collider.CompareTag("Player"))
            {
                return;
            }

            Vector2 normal = collision.GetContact(0).normal;
            Vector2 reflected = Vector2.Reflect(wanderDirection, normal);

            float jitter = Random.Range(-15f, 15f) * Mathf.Deg2Rad;
            float cos = Mathf.Cos(jitter);
            float sin = Mathf.Sin(jitter);
            wanderDirection = new Vector2(
                reflected.x * cos - reflected.y * sin,
                reflected.x * sin + reflected.y * cos
            ).normalized;
        }

        private void HandleDamaged(int amount)
        {
            if (state == State.Dead)
            {
                return;
            }

            if (state == State.Frozen)
            {
                // Any damage breaks the ice and frees the robot (the hit
                // itself already applied its frozen-bonus damage, since
                // Damageable computes/applies damage before firing
                // OnDamaged). Breaking free gets the same pop-away
                // knockback and camera shake as freezing did, so the
                // moment reads with equal physicality in both directions.
                bool recoil = !suppressNextBreakRecoil;
                suppressNextBreakRecoil = false;
                Thaw(shattered: true, flash: recoil);
                Vector2 breakDirection = recoil ? ApplyKnockbackAwayFromPlayer(freezeKnockbackDistance) : Vector2.zero;
                CameraShake.GetOrCreate()?.Pulse(freezeShakeDuration);
                HitStop.GetOrCreate()?.Trigger(iceBreakHitStopDuration);
                Haptics.GetOrCreate()?.Pulse(iceBreakHapticDuration, iceBreakHapticLowFrequency, iceBreakHapticHighFrequency);
                if (recoil)
                {
                    squashEffect?.PlaySquash(breakDirection);
                }

                if (suppressNextFreezeBreakPopup)
                {
                    suppressNextFreezeBreakPopup = false;
                }
                else
                {
                    TextPopupManager.Instance?.SpawnBurst(TextPopupManager.Category.FreezeBreak, transform.position);
                }
            }

            knockbackTimeRemaining = knockbackRecoveryTime;
        }

        /// <summary>
        /// One-shot veto for the FreezeBreak text popup that HandleDamaged
        /// would otherwise spawn on this robot's ice breaking — called by
        /// Flight's Charge-Crash right before its own TakeDamage call, since
        /// the crash VFX already covers that beat and a FreezeBreak burst
        /// would visibly overlap it. Same consume-on-use convention as
        /// ExplosiveObject.SuppressNextExplosionVfx.
        /// </summary>
        public void SuppressNextFreezeBreakPopup()
        {
            suppressNextFreezeBreakPopup = true;
        }

        /// <summary>
        /// One-shot: the next hit that breaks this robot's ice leaves it where
        /// it is, with no pop, squash or white flash. Used by Flare Blast.
        /// </summary>
        public void SuppressNextBreakRecoil()
        {
            suppressNextBreakRecoil = true;
        }

        public void AddFreezeExposure(float amount, bool isNewActivation)
        {
            if (state == State.Dead || state == State.Grabbed || state == State.Thrown)
            {
                return;
            }

            if (state == State.Frozen)
            {
                // Freeze Breath toggles an already-frozen target: a fresh
                // press frees it instead of re-freezing it. A continuing
                // hold that happened to freeze this target mid-stream is
                // NOT a fresh press, so it must not immediately free it
                // again — that would look like the ice melting on its own.
                if (isNewActivation)
                {
                    Thaw(shattered: false);
                }
                return;
            }

            freezeExposure += amount;
            freezeVisual?.SetChillLevel(freezeExposure / freezeThreshold);
            if (freezeExposure >= freezeThreshold)
            {
                Freeze();
            }
        }

        private void Freeze()
        {
            state = State.Frozen;
            rb.linearVelocity = Vector2.zero;
            ApplyKnockbackAwayFromPlayer(freezeKnockbackDistance);
            if (spriteRenderer != null)
            {
                spriteRenderer.color = frozenTint;
            }
            freezeVisual?.PlayFreezeIn();
            CameraShake.GetOrCreate()?.Pulse(freezeShakeDuration);
            Haptics.GetOrCreate()?.Pulse(freezeHapticDuration, freezeHapticLowFrequency, freezeHapticHighFrequency);
            TextPopupManager.Instance?.SpawnBurst(TextPopupManager.Category.FullFreeze, transform.position);
        }

        /// <summary>
        /// A one-time, fixed-distance pop away from the player, applied
        /// directly via rb.position rather than a physics impulse. Used
        /// both at the instant of freezing (FixedUpdate() hard-zeroes
        /// velocity every step while Frozen, which would otherwise cancel
        /// an AddForce-based knockback before it ever produced visible
        /// movement) and at the instant of shattering free, so both
        /// transitions read with the same physical punch. Returns the
        /// away-from-player direction that was applied (Vector2.zero if
        /// nothing was applied), so callers can reuse it to orient other
        /// feedback like the shatter squash.
        /// </summary>
        private Vector2 ApplyKnockbackAwayFromPlayer(float distance)
        {
            if (player == null || distance <= 0f)
            {
                return Vector2.zero;
            }

            Vector2 away = (Vector2)transform.position - (Vector2)player.position;
            if (away.sqrMagnitude < 0.0001f)
            {
                return Vector2.zero;
            }

            Vector2 direction = away.normalized;
            rb.position += direction * distance;
            return direction;
        }

        private void Thaw(bool shattered, bool flash = true)
        {
            state = State.Wander;
            freezeExposure = 0f;
            if (spriteRenderer != null)
            {
                spriteRenderer.color = baseColor;
            }
            if (shattered)
            {
                freezeVisual?.PlayShatter(flash: flash);
            }
            else
            {
                freezeVisual?.PlayThaw();
            }
            // Pick a fresh heading so a just-thawed robot doesn't walk
            // straight back toward wherever it got frozen.
            PickNewWanderDirection();
        }

        public float GetDamageMultiplier()
        {
            return state == State.Frozen ? frozenDamageMultiplier : 1f;
        }

        /// <summary>
        /// Disabling the collider immediately on death closes the same
        /// grab-race window DestructibleObject.HandleDeath guards against:
        /// without this, PlayerGrabAbility could grab an already-dying
        /// robot during DamageFlashAndDestroy's shrink-out.
        /// </summary>
        private void HandleDeath()
        {
            state = State.Dead;
            rb.linearVelocity = Vector2.zero;
            if (col != null)
            {
                col.enabled = false;
            }
        }

        /// <summary>
        /// Mounts this robot onto the player: disables its collider (so it
        /// doesn't block the player it's riding on top of) and parents it to
        /// the player's transform at a fixed carry offset. Switched to
        /// Kinematic for the duration of the grab — a Dynamic Rigidbody2D's
        /// world position is owned by the physics engine each step, so
        /// parenting it alone does NOT make it follow a moving parent (it
        /// just stays put in world space where it was grabbed, even with
        /// velocity zeroed). Kinematic bodies, by contrast, are driven by
        /// their transform, so once parented they track the carrier every
        /// frame like a true passenger. Switched back to Dynamic in Throw().
        /// Records whether the robot was Frozen at the moment of the grab
        /// (state is about to be overwritten to Grabbed, which would
        /// otherwise silently erase that fact) so Land() can still break
        /// the ice on impact even though state no longer reads Frozen by
        /// the time the throw lands.
        /// </summary>
        public void BeginGrab(Transform carrier)
        {
            wasFrozenWhenGrabbed = state == State.Frozen;
            state = State.Grabbed;
            rb.linearVelocity = Vector2.zero;
            rb.bodyType = RigidbodyType2D.Kinematic;
            if (col != null)
            {
                col.enabled = false;
            }
            transform.SetParent(carrier, worldPositionStays: false);
            transform.localPosition = grabLocalOffset;
            transform.localRotation = Quaternion.identity;
        }

        /// <summary>
        /// Releases this robot from the player and sends it flying a fixed
        /// distance along direction, landing after throwDuration regardless
        /// of what's in the way — same fixed-arc convention as
        /// DestructibleObject.Throw, but driven via rb.position (this object
        /// has a Rigidbody2D) rather than transform.position. Restores the
        /// Dynamic body type (set to Kinematic by BeginGrab) so the robot
        /// participates in physics collisions again once it lands.
        /// </summary>
        public void Throw(Vector2 direction, GameObject thrower)
        {
            state = State.Thrown;
            rb.bodyType = RigidbodyType2D.Dynamic;
            transform.SetParent(null, worldPositionStays: true);

            Vector2 dir = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector2.right;
            if (throwRoutine != null)
            {
                StopCoroutine(throwRoutine);
            }
            throwRoutine = StartCoroutine(ThrowRoutine(dir, thrower));
        }

        private IEnumerator ThrowRoutine(Vector2 direction, GameObject thrower)
        {
            Vector2 start = transform.position;
            Vector2 target = LevelBounds.Clamp(start + direction * throwDistance);

            float t = 0f;
            while (t < throwDuration)
            {
                t += Time.deltaTime;
                rb.position = Vector2.Lerp(start, target, Mathf.Clamp01(t / throwDuration));
                yield return null;
            }

            rb.position = target;
            throwRoutine = null;
            Land(direction, thrower);
        }

        /// <summary>
        /// Same landing beat as DestructibleObject.Land (self-damage, then
        /// Destructible-style outward AOE damage/knockback, shake/hit-stop/
        /// squash), except a robot that survives the self-damage resumes
        /// wandering with a freshly-picked direction instead of staying put
        /// — a thrown enemy simply continues moving around afterward.
        /// </summary>
        private void Land(Vector2 direction, GameObject thrower)
        {
            if (col != null)
            {
                col.enabled = true;
            }

            if (wasFrozenWhenGrabbed)
            {
                wasFrozenWhenGrabbed = false;
                Thaw(shattered: true);
                TextPopupManager.Instance?.SpawnBurst(TextPopupManager.Category.FreezeBreak, transform.position);
            }
            else
            {
                DustParticle.SpawnCluster(dustParticlePrefab, transform.position + Vector3.up * dustSpawnHeightOffset);
                TextPopupManager.Instance?.SpawnBurst(TextPopupManager.Category.Throw, transform.position);
                throwImpactSound?.PlayThrow();
            }

            damageable.TakeDamage(throwSelfDamage, new DamageInfo(thrower, Vector2.zero, 0f));

            AttackUtility.OverlapCircleAndDamageRadial(
                transform.position,
                throwImpactRadius,
                throwAoeLayers,
                throwAoeDamage,
                thrower,
                throwAoeKnockbackForce,
                out _,
                (hit, dir) => hit.GetComponentInParent<HitSquashEffect>()?.PlaySquash(dir),
                exclude: col);

            CameraShake.GetOrCreate()?.Pulse(throwImpactShakeDuration, throwImpactShakeAmplitude);
            HitStop.GetOrCreate()?.Trigger(throwImpactHitStopDuration);
            Haptics.GetOrCreate()?.Pulse(throwImpactHapticDuration, throwImpactHapticLowFrequency, throwImpactHapticHighFrequency);
            squashEffect?.PlaySquash(direction);

            if (damageable.IsDead)
            {
                // HandleDeath already fired (disabling the collider again)
                // — don't resume wandering into the death sequence.
                return;
            }

            state = State.Wander;
            PickNewWanderDirection();
        }
    }
}
