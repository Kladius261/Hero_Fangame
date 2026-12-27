using UnityEngine;
using HeroFangame.Combat;
using HeroFangame.Core;
using HeroFangame.Camera;
using HeroFangame.Interactables;
using HeroFangame.UI;

namespace HeroFangame.Player
{
    /// <summary>
    /// One-button (F) punch combo. Each press advances a 3-step combo chain
    /// that resets after a short window of no input. Each step spawns a brief
    /// overlap hitbox in front of the player on the Enemy/Destructible layers.
    /// </summary>
    [RequireComponent(typeof(PlayerInputHandler))]
    [RequireComponent(typeof(PlayerController))]
    [RequireComponent(typeof(PunchHitEffect))]
    [RequireComponent(typeof(PunchHitSound))]
    [RequireComponent(typeof(PunchSwingSound))]
    [RequireComponent(typeof(GritGauge))]
    public class PlayerCombat : MonoBehaviour
    {
        [Header("Combo")]
        [SerializeField] private int comboLength = 3;
        [SerializeField] private float comboResetTime = 0.8f;
        [SerializeField] private int[] comboDamage = { 1, 1, 2 };

        [Header("Hitbox")]
        [SerializeField] private Vector2 hitboxSize = new Vector2(1.2f, 1f);
        [SerializeField] private float hitboxDistance = 0.8f;
        [SerializeField] private LayerMask hittableLayers;
        [SerializeField] private float knockbackForce = 6f;

        [Header("Hit Juice")]
        [SerializeField] private float hitShakeDuration = 0.08f;
        [SerializeField] private float hitShakeAmplitudeMultiplier = 1.25f;
        [SerializeField] private float hitStopDuration = 0.1f;
        [SerializeField] private float hitHapticDuration = 0.1f;
        [SerializeField] private float hitHapticLowFrequency = 0.6f;
        [SerializeField] private float hitHapticHighFrequency = 1f;

        private PlayerInputHandler input;
        private PlayerController controller;
        private PunchHitEffect hitEffect;
        private PunchHitSound hitSound;
        private PunchSwingSound swingSound;
        private GritGauge grit;

        private int comboStep;
        private float comboTimer;

        private void Awake()
        {
            input = GetComponent<PlayerInputHandler>();
            controller = GetComponent<PlayerController>();
            hitEffect = GetComponent<PunchHitEffect>();
            hitSound = GetComponent<PunchHitSound>();
            swingSound = GetComponent<PunchSwingSound>();
            grit = GetComponent<GritGauge>();
        }

        private void OnEnable()
        {
            input.OnPunch += HandlePunch;
        }

        private void OnDisable()
        {
            input.OnPunch -= HandlePunch;
        }

        private void Update()
        {
            if (comboStep > 0)
            {
                comboTimer -= Time.deltaTime;
                if (comboTimer <= 0f)
                {
                    comboStep = 0;
                }
            }
        }

        private void HandlePunch()
        {
            if (controller.IsFlightMode || controller.IsGrabStance)
            {
                return;
            }

            // Plays on every real attack attempt regardless of whether it
            // connects -- called before hit detection below so it sounds
            // slightly before the regular-hit layer on frames where the
            // punch actually lands.
            swingSound.PlaySwing();

            int damage = comboDamage[Mathf.Clamp(comboStep, 0, comboDamage.Length - 1)];

            Vector2 origin = (Vector2)transform.position + controller.Facing * hitboxDistance;
            float angle = Vector2.SignedAngle(Vector2.right, controller.Facing);

            Collider2D[] hits = AttackUtility.OverlapBox(origin, hitboxSize, angle, hittableLayers, out int hitCount);

            // Capture each target's frozen/explosive state before damage lands
            // -- HandleDamaged already spawns its own FreezeBreak or Explosion
            // popup for those cases, so RegularHit's popup below must be
            // skipped for those targets to avoid both popups appearing at once.
            bool[] wasFrozen = new bool[hitCount];
            bool[] isExplosive = new bool[hitCount];
            for (int i = 0; i < hitCount; i++)
            {
                var hit = hits[i];
                wasFrozen[i] = hit != null && (hit.GetComponentInParent<IFreezable>()?.IsFrozen ?? false);
                isExplosive[i] = hit != null && hit.GetComponentInParent<ExplosiveObject>() != null;
            }

            AttackUtility.ApplyDamage(hits, hitCount, damage, gameObject, controller.Facing, knockbackForce);

            bool landedHit = false;
            for (int i = 0; i < hitCount; i++)
            {
                var hit = hits[i];
                if (hit == null)
                {
                    continue;
                }
                var damageable = hit.GetComponentInParent<Damageable>();
                if (damageable != null)
                {
                    landedHit = true;
                    hitEffect.PlayRandomAt(hit.bounds.center);
                    if (!wasFrozen[i] && !isExplosive[i])
                    {
                        // Regular-hit audio/popup only for non-explosive,
                        // non-frozen targets -- those play their own
                        // explosion/break-free sound instead.
                        hitSound.PlayRandom();
                        TextPopupManager.Instance?.SpawnBurst(TextPopupManager.Category.RegularHit, hit.bounds.center);
                    }
                    hit.GetComponentInParent<HitSquashEffect>()?.PlaySquash(controller.Facing);
                }
            }

            if (landedHit)
            {
                grit.AddActionGrit();
                CameraShake.GetOrCreate()?.Pulse(hitShakeDuration, hitShakeAmplitudeMultiplier);
                HitStop.GetOrCreate()?.Trigger(hitStopDuration);
                Haptics.GetOrCreate()?.Pulse(hitHapticDuration, hitHapticLowFrequency, hitHapticHighFrequency);
            }

            comboStep = (comboStep + 1) % Mathf.Max(1, comboLength);
            comboTimer = comboResetTime;
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            Vector2 facing = Application.isPlaying && controller != null ? controller.Facing : Vector2.right;
            Vector2 origin = (Vector2)transform.position + facing * hitboxDistance;
            Gizmos.color = Color.red;
            Gizmos.matrix = Matrix4x4.TRS(origin, Quaternion.Euler(0, 0, Vector2.SignedAngle(Vector2.right, facing)), Vector3.one);
            Gizmos.DrawWireCube(Vector3.zero, hitboxSize);
        }
#endif
    }
}
