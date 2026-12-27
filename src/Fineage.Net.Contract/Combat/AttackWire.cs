using System;

namespace Fineage.Net.Contract
{
    /// <summary>
    /// Mobius Interlude <c>Attack</c> / Fineage <see cref="NetOpcode.AttackState"/> hit-list tail limits.
    /// Polearm splash uses up to <c>AtkCountMax - 1</c> extra targets (<c>doAttackHitByPole</c>);
    /// max <c>atkCountMax</c> on Interlude CT0 is 8 (base 1 + Fell Swoop +7).
    /// </summary>
    public static class AttackWire
    {
        /// <summary>Maximum Mobius <c>atkCountMax</c> (primary + splash cap).</summary>
        public const int MaxAtkCountMax = 8;

        /// <summary>Maximum polearm splash victims per swing (<c>AtkCountMax - 1</c>).</summary>
        public const int MaxPoleSplashHits = MaxAtkCountMax - 1;

        /// <summary>Legacy positive hit count: dual / fist second row only (no per-row target id).</summary>
        public const int MaxLegacyPositiveExtraHitCount = 8;

        /// <summary>
        /// Extended negative hit count: tail rows carry <c>TargetObjectId</c> per splash hit.
        /// Must be at least <see cref="MaxPoleSplashHits"/>.
        /// </summary>
        public const int MaxExtendedExtraHitCount = MaxLegacyPositiveExtraHitCount;

        /// <summary>
        /// Validates a legacy positive extra-hit count without using <see cref="Math.Abs(int)"/>.
        /// </summary>
        public static bool TryGetLegacyPositiveExtraHitCount(int wireCount, out int extraHitCount)
        {
            extraHitCount = 0;
            if (wireCount <= 0 || wireCount > MaxLegacyPositiveExtraHitCount)
                return false;
            extraHitCount = wireCount;
            return true;
        }

        /// <summary>
        /// Validates a negative wire count and returns the number of extended rows without <see cref="Math.Abs(int)"/>.
        /// </summary>
        public static bool TryGetExtendedExtraHitCount(int wireCount, out int extraHitCount)
        {
            extraHitCount = 0;
            if (wireCount >= 0 || wireCount == int.MinValue)
                return false;
            int rows = -wireCount;
            if (rows > MaxExtendedExtraHitCount)
                return false;
            extraHitCount = rows;
            return true;
        }

        /// <summary>Clamp a game-side extra-hit list before encoding (server must not throw on overflow).</summary>
        public static int ClampExtraHitCount(int count, bool extended) =>
            Math.Min(count, extended ? MaxExtendedExtraHitCount : MaxLegacyPositiveExtraHitCount);
    }
}