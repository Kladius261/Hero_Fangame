using UnityEngine;
using HeroFangame.Core;

namespace HeroFangame.Combat
{
    /// <summary>
    /// Shared overlap-query + damage-application helper used by punches,
    /// Heat Vision, and Freeze Breath so all three attacks stay consistent.
    /// </summary>
    public static class AttackUtility
    {
        /// <summary>
        /// Result of a single-target beam query: whether anything was hit, the
        /// resolved Damageable (if any), the exact surface point (for beam
        /// clipping / VFX placement), and the collider (for contact tracking).
        /// </summary>
        public struct BeamHitResult
        {
            public bool DidHit;
            public Collider2D Collider;
            public Damageable Target;
            public Vector2 Point;
            public Vector2 Normal;
            public float Distance;
        }

        // Reusable buffers for the NonAlloc Physics2D query variants below —
        // these queries run every frame while Heat Vision / Freeze Breath is
        // held, so a fresh managed array per call would otherwise churn GC
        // continuously. Sized generously for expected on-screen hit counts;
        // results are trimmed to the actual hit count returned by Unity.
        private static readonly RaycastHit2D[] raycastBuffer = new RaycastHit2D[32];
        private static readonly Collider2D[] colliderBuffer = new Collider2D[32];

        /// <summary>
        /// Sweeps a thin box along <paramref name="direction"/> for
        /// <paramref name="maxDistance"/> and returns only the single closest
        /// hit, with no damage/knockback side effects, so callers can apply
        /// their own damage/knockback cadence (e.g. Heat Vision's single-target,
        /// per-second-knockback beam). Unlike OverlapBoxAndDamage below, this
        /// never hits more than one target.
        /// </summary>
        public static BeamHitResult BoxCastSinglePeek(
            Vector2 origin,
            Vector2 boxThickness,
            Vector2 direction,
            float maxDistance,
            LayerMask mask)
        {
            direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector2.right;
            float angle = Vector2.SignedAngle(Vector2.right, direction);
            int hitCount = Physics2D.BoxCastNonAlloc(origin, boxThickness, angle, direction, raycastBuffer, maxDistance, mask);

            bool found = false;
            RaycastHit2D closest = default;
            float closestDist = float.MaxValue;
            for (int i = 0; i < hitCount; i++)
            {
                var h = raycastBuffer[i];
                if (h.collider == null)
                {
                    continue;
                }
                if (h.distance < closestDist)
                {
                    closestDist = h.distance;
                    closest = h;
                    found = true;
                }
            }

            return new BeamHitResult
            {
                DidHit = found,
                Collider = found ? closest.collider : null,
                Target = found ? closest.collider.GetComponentInParent<Damageable>() : null,
                Point = found ? closest.point : origin + direction * maxDistance,
                Normal = found ? closest.normal : -direction,
                Distance = found ? closest.distance : maxDistance,
            };
        }

        /// <summary>
        /// Runs an OverlapBox against the given mask, applies damage + knockback
        /// via Damageable.TakeDamage to every hit, and returns the hit colliders
        /// via a shared internal buffer with <paramref name="hitCount"/> valid
        /// entries at the front — only indices [0, hitCount) are meaningful;
        /// callers must not hold onto the returned array past their own use,
        /// since it's reused by the next NonAlloc query.
        /// </summary>
        public static Collider2D[] OverlapBoxAndDamage(
            Vector2 center,
            Vector2 size,
            float angle,
            LayerMask mask,
            int damage,
            GameObject source,
            Vector2 knockbackDirection,
            float knockbackForce,
            out int hitCount)
        {
            hitCount = Physics2D.OverlapBoxNonAlloc(center, size, angle, colliderBuffer, mask);
            ApplyDamage(colliderBuffer, hitCount, damage, source, knockbackDirection, knockbackForce);
            return colliderBuffer;
        }

        /// <summary>
        /// Query-only variant of OverlapBoxAndDamage: returns the hit
        /// colliders without applying any damage, so a caller can act on the
        /// hit set first (e.g. Freeze Breath applying freeze exposure) and
        /// apply damage afterward via <see cref="ApplyDamage"/> — needed so
        /// an IFreezable that also dies from a single point of damage (like
        /// ExplosiveObject) can see its freeze exposure land before the
        /// paired chip damage would otherwise detonate it.
        /// </summary>
        public static Collider2D[] OverlapBox(
            Vector2 center,
            Vector2 size,
            float angle,
            LayerMask mask,
            out int hitCount)
        {
            hitCount = Physics2D.OverlapBoxNonAlloc(center, size, angle, colliderBuffer, mask);
            return colliderBuffer;
        }

        /// <summary>
        /// Query-only overlap against an arbitrary 2D region (used by Freeze
        /// Breath's fan): a circle broad-phase, then each candidate is kept
        /// only if the region <paramref name="contains"/> some point that
        /// actually belongs to it. A collider counts as hit if a point on a
        /// grid across its bounds lies both inside the collider and inside
        /// the region, or if the collider's closest point to any of
        /// <paramref name="probePoints"/> (sampled along the region's
        /// centerline) lies inside the region -- the latter catches thin or
        /// small colliders the grid could step over. Misses are compacted
        /// out of the shared buffer, so only [0, hitCount) is meaningful.
        /// </summary>
        public static Collider2D[] OverlapShape(
            Vector2 broadPhaseCenter,
            float broadPhaseRadius,
            LayerMask mask,
            System.Func<Vector2, bool> contains,
            Vector2[] probePoints,
            out int hitCount)
        {
            int candidates = Physics2D.OverlapCircleNonAlloc(broadPhaseCenter, broadPhaseRadius, colliderBuffer, mask);
            int kept = 0;
            for (int i = 0; i < candidates; i++)
            {
                var candidate = colliderBuffer[i];
                if (candidate != null && ColliderTouchesRegion(candidate, contains, probePoints))
                {
                    colliderBuffer[kept++] = candidate;
                }
            }
            for (int i = kept; i < candidates; i++)
            {
                colliderBuffer[i] = null;
            }
            hitCount = kept;
            return colliderBuffer;
        }

        private static bool ColliderTouchesRegion(Collider2D collider, System.Func<Vector2, bool> contains, Vector2[] probePoints)
        {
            if (probePoints != null)
            {
                for (int i = 0; i < probePoints.Length; i++)
                {
                    if (contains(collider.ClosestPoint(probePoints[i])))
                    {
                        return true;
                    }
                }
            }

            Bounds b = collider.bounds;
            int steps = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(b.size.x, b.size.y) / 0.4f), 2, 8);
            for (int ix = 0; ix <= steps; ix++)
            {
                for (int iy = 0; iy <= steps; iy++)
                {
                    var p = new Vector2(
                        Mathf.Lerp(b.min.x, b.max.x, ix / (float)steps),
                        Mathf.Lerp(b.min.y, b.max.y, iy / (float)steps));
                    if (contains(p) && collider.OverlapPoint(p))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Query-only circle overlap: returns the hit colliders without
        /// applying any damage — used by targeting/auto-aim scans (e.g.
        /// AbilityAimController.FindAutoAimAngleDegrees) that only need to
        /// inspect candidates, not damage them.
        /// </summary>
        public static Collider2D[] OverlapCircle(
            Vector2 center,
            float radius,
            LayerMask mask,
            out int hitCount)
        {
            hitCount = Physics2D.OverlapCircleNonAlloc(center, radius, colliderBuffer, mask);
            return colliderBuffer;
        }

        public static Collider2D[] OverlapCircleAndDamage(
            Vector2 center,
            float radius,
            LayerMask mask,
            int damage,
            GameObject source,
            Vector2 knockbackDirection,
            float knockbackForce,
            out int hitCount)
        {
            hitCount = Physics2D.OverlapCircleNonAlloc(center, radius, colliderBuffer, mask);
            ApplyDamage(colliderBuffer, hitCount, damage, source, knockbackDirection, knockbackForce);
            return colliderBuffer;
        }

        /// <summary>
        /// Like OverlapCircleAndDamage, but knocks each hit away from
        /// <paramref name="center"/> individually instead of pushing every
        /// hit in one shared direction — used by Flight's liftoff/landing
        /// AOE, where surrounding enemies should scatter outward rather than
        /// all fly off the same way. <paramref name="exclude"/> optionally
        /// skips one collider entirely (damage, knockback, and callback) —
        /// used by Charge's crash splash so the primary target it already
        /// full-damaged via its own direct hit isn't also double-dipped by
        /// the secondary AOE pass.
        /// </summary>
        public static Collider2D[] OverlapCircleAndDamageRadial(
            Vector2 center,
            float radius,
            LayerMask mask,
            int damage,
            GameObject source,
            float knockbackForce,
            out int hitCount,
            System.Action<Collider2D, Vector2> onHit = null,
            Collider2D exclude = null)
        {
            hitCount = Physics2D.OverlapCircleNonAlloc(center, radius, colliderBuffer, mask);
            for (int i = 0; i < hitCount; i++)
            {
                var hit = colliderBuffer[i];
                if (hit == null || hit == exclude)
                {
                    continue;
                }
                var damageable = hit.GetComponentInParent<Damageable>();
                if (damageable == null)
                {
                    continue;
                }

                Vector2 direction = ((Vector2)hit.bounds.center - center);
                direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector2.right;

                damageable.TakeDamage(damage, new DamageInfo(source, direction, knockbackForce));

                var rb = hit.attachedRigidbody;
                if (rb != null && knockbackForce > 0f)
                {
                    rb.AddForce(direction * knockbackForce, ForceMode2D.Impulse);
                }

                onHit?.Invoke(hit, direction);
            }
            return colliderBuffer;
        }

        public static void ApplyDamage(
            Collider2D[] hits,
            int hitCount,
            int damage,
            GameObject source,
            Vector2 knockbackDirection,
            float knockbackForce)
        {
            var info = new DamageInfo(source, knockbackDirection, knockbackForce);
            for (int i = 0; i < hitCount; i++)
            {
                var hit = hits[i];
                if (hit == null)
                {
                    continue;
                }
                var damageable = hit.GetComponentInParent<Damageable>();
                if (damageable == null)
                {
                    continue;
                }
                damageable.TakeDamage(damage, info);

                var rb = hit.attachedRigidbody;
                if (rb != null && knockbackForce > 0f)
                {
                    rb.AddForce(knockbackDirection.normalized * knockbackForce, ForceMode2D.Impulse);
                }
            }
        }
    }
}
