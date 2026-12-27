using UnityEngine;
using HeroFangame.Core;

namespace HeroFangame.Player
{
    /// <summary>
    /// Flare Blast (A / left trigger). Spends a full Grit meter to enter the
    /// enhanced form, which lasts until the meter has drained back to 0.
    /// The blast's VFX and AOE damage, and the form's stat and skill changes,
    /// are not implemented yet: the blast only logs a message and the form
    /// only tints the player's sprite.
    /// </summary>
    [RequireComponent(typeof(PlayerInputHandler))]
    [RequireComponent(typeof(PlayerController))]
    [RequireComponent(typeof(GritGauge))]
    public class FlareBlastAbility : MonoBehaviour
    {
        [Header("Enhanced Form")]
        [Tooltip("Seconds the Grit meter takes to drain from full to empty.")]
        [SerializeField] private float enhancedDuration = 10f;
        [SerializeField] private Color enhancedColor = Color.black;

        private PlayerInputHandler input;
        private PlayerController controller;
        private GritGauge grit;
        private SpriteRenderer spriteRenderer;
        private FlashEffect flash;
        private Color baselineColor;

        public bool IsEnhanced { get; private set; }

        private void Awake()
        {
            input = GetComponent<PlayerInputHandler>();
            controller = GetComponent<PlayerController>();
            grit = GetComponent<GritGauge>();
            spriteRenderer = GetComponent<SpriteRenderer>();
            flash = GetComponent<FlashEffect>();
            if (spriteRenderer != null)
            {
                baselineColor = spriteRenderer.color;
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
        }

        private void HandleFlareBlast()
        {
            // Same restrictions as the other abilities: not mid-Dash, not
            // while carrying, not while a beam or breath holds the player.
            if (controller.IsFlightMode || controller.IsGrabStance || controller.IsMovementLocked)
            {
                return;
            }

            if (!grit.TryBeginDrain(enhancedDuration))
            {
                return;
            }

            Debug.Log("Flare Blast Triggered");
            EnterEnhancedForm();
        }

        private void EnterEnhancedForm()
        {
            IsEnhanced = true;
            SetBodyColor(enhancedColor);
        }

        private void ExitEnhancedForm()
        {
            IsEnhanced = false;
            SetBodyColor(baselineColor);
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
