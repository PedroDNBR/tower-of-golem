using System.Collections.Generic;

namespace TW
{
    /// <summary>
    /// Damage multiplier applied when <paramref name="attacker"/> hits <paramref name="defender"/>.
    /// Everything deals full damage unless listed in <see cref="Overrides"/>.
    /// </summary>
    public static class DamageMultiplier
    {
        public const float Default = 1f;
        public const float Immune = 0f;

        private static readonly Dictionary<(Elements defender, Elements attacker), float> Overrides = new()
        {
            { (Elements.Fire, Elements.Fire), Immune },
        };

        public static float Get(Elements defender, Elements attacker) =>
            Overrides.TryGetValue((defender, attacker), out float multiplier) ? multiplier : Default;
    }
}
