namespace TW.Sandbox.Sim
{
    /// <summary>
    /// Angle maths in pure Fix64: power series and integer arithmetic only, never float trig, so every
    /// peer gets the same bits. Float sin/cos/atan are not specified by IEEE (each libm rounds them its own
    /// way); a series over Fix64 is just adds, multiplies and divides, which are.
    /// </summary>
    public static class FixAngles
    {
        public static readonly Fix64 Pi = Fix64.FromDouble(System.Math.PI);
        public static readonly Fix64 HalfPi = Fix64.FromDouble(System.Math.PI / 2.0);
        private static readonly Fix64 TwoPi = Fix64.FromDouble(System.Math.PI * 2.0);
        private static readonly Fix64 DegToRad = Fix64.FromDouble(System.Math.PI / 180.0);

        /// <summary>cos(degrees), any range. Error well under 1e-4.</summary>
        public static Fix64 CosDegrees(Fix64 degrees)
        {
            SinCos(degrees * DegToRad, out _, out Fix64 cos);
            return cos;
        }

        /// <summary>
        /// sin and cos of an angle in radians, any range. Folded onto [0, pi/2] (sin is odd, cos even,
        /// and sin(pi - x) = sin x, cos(pi - x) = -cos x) so a short Taylor series is exact to ~1e-9.
        /// </summary>
        public static void SinCos(Fix64 radians, out Fix64 sin, out Fix64 cos)
        {
            Fix64 x = radians;
            while (x > Pi) x -= TwoPi;
            while (x < -Pi) x += TwoPi;

            bool negativeSin = x < Fix64.Zero;
            if (negativeSin) x = -x;
            bool pastRightAngle = x > HalfPi;
            if (pastRightAngle) x = Pi - x;

            Fix64 x2 = x * x;
            Fix64 sinTerm = x, sinSum = x;
            Fix64 cosTerm = Fix64.One, cosSum = Fix64.One;
            for (int n = 1; n <= 8; n++)
            {
                sinTerm = -sinTerm * x2 / Fix64.FromInt(2 * n * (2 * n + 1));
                sinSum += sinTerm;
                cosTerm = -cosTerm * x2 / Fix64.FromInt((2 * n - 1) * (2 * n));
                cosSum += cosTerm;
            }

            sin = negativeSin ? -sinSum : sinSum;
            cos = pastRightAngle ? -cosSum : cosSum;
        }

        /// <summary>atan2(y, x) in radians, in [-pi, pi]; 0 for the zero vector.</summary>
        public static Fix64 Atan2(Fix64 y, Fix64 x)
        {
            if (x == Fix64.Zero && y == Fix64.Zero) return Fix64.Zero;

            Fix64 ax = Fix64.Abs(x), ay = Fix64.Abs(y);
            bool steep = ay > ax;
            Fix64 angle = AtanUnit(steep ? ax / ay : ay / ax);
            if (steep) angle = HalfPi - angle;
            if (x < Fix64.Zero) angle = Pi - angle;
            return y < Fix64.Zero ? -angle : angle;
        }

        /// <summary>
        /// atan(z) for z in [0, 1]. Two half-angle steps, atan z = 2 atan(z / (1 + sqrt(1 + z^2))), bring z
        /// under tan(pi/16) ~ 0.2, where the alternating series converges fast.
        /// </summary>
        private static Fix64 AtanUnit(Fix64 z)
        {
            for (int i = 0; i < 2; i++) z = z / (Fix64.One + Fix64.Sqrt(Fix64.One + z * z));

            Fix64 z2 = z * z;
            Fix64 power = z, sum = z;
            for (int n = 1; n <= 8; n++)
            {
                power = -power * z2;
                sum += power / Fix64.FromInt(2 * n + 1);
            }
            return sum * Fix64.FromInt(4);
        }
    }
}
