using System.Collections.Generic;
using UnityEngine;

namespace HeroFangame.Player
{
    /// <summary>
    /// Free 2D movement (no gravity) and persistent facing direction. Also
    /// exposes a thin "flight mode" flag (used only to gate other abilities
    /// while a Dash is in progress — see IsFlightMode) and a velocity
    /// override hook driven entirely by FlightAbility — this class stays a
    /// dumb movement executor and owns none of the dash/charge state itself.
    /// </summary>
    [RequireComponent(typeof(Rigidbody2D))]
    [RequireComponent(typeof(PlayerInputHandler))]
    public class PlayerController : MonoBehaviour
    {
        [Header("Movement")]
        [SerializeField] private float moveSpeed = 6f;
        [SerializeField] private float grabStanceMoveSpeedMultiplier = 0.75f;

        // Sideways share of the (normalized) move input needed to turn: about
        // 17 degrees off vertical.
        private const float MinSidewaysToTurn = 0.3f;

        private Rigidbody2D rb;
        private PlayerInputHandler input;
        private RigidbodyConstraints2D unlockedConstraints;

        // Multiple abilities (Heat Vision, Freeze Breath, ...) can each want
        // to lock movement at once. Tracking requesters individually (rather
        // than a single shared bool) means one ability releasing its lock in
        // a given frame can never stomp a different ability's still-active
        // lock, regardless of Update() execution order between them.
        private readonly HashSet<object> movementLockers = new HashSet<object>();

        /// <summary>
        /// 8-way direction of the last movement input, including straight
        /// up/down -- what punches and throws aim along.
        /// </summary>
        public Vector2 Facing { get; private set; } = Vector2.right;

        /// <summary>
        /// Which side the character faces: always Vector2.left or
        /// Vector2.right, and only changed by input that actually leans
        /// sideways, so Up/Down never turn the character around. Heat Vision,
        /// Freeze Breath and the Dash fire along this.
        /// </summary>
        public Vector2 HorizontalFacing { get; private set; } = Vector2.right;

        public bool IsMovementLocked => movementLockers.Count > 0;
        public bool IsFlightMode { get; private set; }
        public bool IsGrabStance { get; private set; }

        /// <summary>
        /// Stops input-driven movement and anchors the body in place, so
        /// nothing that bumps into the player (wandering enemies, etc.) can
        /// push it off its spot until every requester has unlocked. Zeroing
        /// velocity alone isn't enough: the physics solver would still shove
        /// a Dynamic body around on contact.
        /// </summary>
        public void LockMovement(object requester)
        {
            if (movementLockers.Add(requester) && movementLockers.Count == 1)
            {
                rb.linearVelocity = Vector2.zero;
                rb.constraints = unlockedConstraints | RigidbodyConstraints2D.FreezePosition;
            }
        }

        public void UnlockMovement(object requester)
        {
            if (movementLockers.Remove(requester) && movementLockers.Count == 0)
            {
                rb.constraints = unlockedConstraints;
            }
        }

        public void SetFlightMode(bool active)
        {
            IsFlightMode = active;
        }

        /// <summary>
        /// Toggled by PlayerGrabAbility while an object is mounted on the
        /// player. Deliberately NOT implemented via LockMovement — grab
        /// stance must still allow movement (just slower), unlike Heat
        /// Vision/Freeze Breath/beam-lock which fully freeze movement.
        /// </summary>
        public void SetGrabStance(bool active)
        {
            IsGrabStance = active;
        }

        private Vector2? velocityOverride;

        /// <summary>
        /// Drives movement directly (e.g. FlightAbility's Charge), bypassing
        /// normal input-driven movement entirely. Pass null to release the
        /// override and return to normal movement resolution.
        /// </summary>
        public void SetVelocityOverride(Vector2? velocity)
        {
            velocityOverride = velocity;
        }

        private void Awake()
        {
            rb = GetComponent<Rigidbody2D>();
            rb.gravityScale = 0f;
            unlockedConstraints = rb.constraints;
            input = GetComponent<PlayerInputHandler>();
        }

        private void Update()
        {
            Vector2 move = input.MoveInput;
            if (!IsMovementLocked && move.sqrMagnitude > 0.0001f)
            {
                Facing = move.normalized;

                // The margin keeps an analog stick pushed not-quite-straight
                // up or down from counting as a turn.
                if (Mathf.Abs(Facing.x) > MinSidewaysToTurn)
                {
                    HorizontalFacing = Facing.x < 0f ? Vector2.left : Vector2.right;
                }
            }
        }

        private void FixedUpdate()
        {
            if (velocityOverride.HasValue)
            {
                rb.linearVelocity = velocityOverride.Value;
                return;
            }

            if (IsMovementLocked)
            {
                rb.linearVelocity = Vector2.zero;
                return;
            }

            float speed = moveSpeed * (IsGrabStance ? grabStanceMoveSpeedMultiplier : 1f);
            rb.linearVelocity = input.MoveInput.normalized * speed;
        }
    }
}
