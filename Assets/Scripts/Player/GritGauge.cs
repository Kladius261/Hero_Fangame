using System;
using UnityEngine;
using HeroFangame.UI;

namespace HeroFangame.Player
{
    /// <summary>
    /// The Grit meter. Fills by a flat amount for each offensive action that
    /// lands (punch, Heat Vision, Freeze Breath, throw) and caps at max, so
    /// overflow is wasted. Once full it can be spent: it then drains steadily
    /// to 0, doubling as the on-screen timer for the enhanced form, and
    /// ignores all fill until it is empty again.
    /// </summary>
    public class GritGauge : MonoBehaviour
    {
        // Absorbs float error so many small gains still add up to a full meter.
        private const float FullTolerance = 0.001f;

        [SerializeField] private float max = 100f;
        [SerializeField] private float gritPerAction = 10f;

        public float Max => max;
        public float Current { get; private set; }
        public bool IsDraining { get; private set; }
        public bool IsFull => Current >= max;

        /// <summary>
        /// Holds a started drain at its current level, for the stretch between
        /// spending the meter and the enhanced form actually beginning.
        /// </summary>
        public bool DrainHeld { get; set; }

        /// <summary>Raised once, when a drain reaches 0.</summary>
        public event Action OnDrained;

        private float drainPerSecond;

        private void Awake()
        {
            GritGaugeUI.GetOrCreate(this);
        }

        private void Update()
        {
            if (!IsDraining || DrainHeld)
            {
                return;
            }

            Current = Mathf.MoveTowards(Current, 0f, drainPerSecond * Time.deltaTime);
            if (Current <= 0f)
            {
                IsDraining = false;
                OnDrained?.Invoke();
            }
        }

        /// <summary>Credits one offensive action. Does nothing while draining.</summary>
        public void AddActionGrit()
        {
            if (IsDraining)
            {
                return;
            }

            Current = Mathf.Min(max, Current + gritPerAction);
            if (Current >= max - FullTolerance)
            {
                Current = max;
            }
        }

        /// <summary>
        /// Starts emptying a full meter over <paramref name="duration"/>
        /// seconds. Returns false if it isn't full or is already draining.
        /// </summary>
        public bool TryBeginDrain(float duration)
        {
            if (IsDraining || !IsFull)
            {
                return false;
            }

            IsDraining = true;
            drainPerSecond = max / Mathf.Max(0.1f, duration);
            return true;
        }
    }
}
