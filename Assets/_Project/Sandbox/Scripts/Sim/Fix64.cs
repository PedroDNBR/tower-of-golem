using System;

namespace TW.Sandbox.Sim
{
    /// <summary>
    /// Q31.32 fixed-point number. Every arithmetic result is defined by integer operations only,
    /// so the same inputs produce bit-identical outputs on any CPU, OS or compiler.
    /// This is what makes "predicted(tick) == server(tick)" a testable invariant instead of a hope.
    /// Deliberately has no trig: a sphere is rotationally symmetric, so the solver never needs it.
    /// </summary>
    public readonly struct Fix64 : IEquatable<Fix64>, IComparable<Fix64>
    {
        public const int FractionalBits = 32;
        private const long OneRaw = 1L << FractionalBits;
        private const long HalfRaw = 1L << (FractionalBits - 1);

        public readonly long Raw;

        private Fix64(long raw) => Raw = raw;

        public static Fix64 FromRaw(long raw) => new Fix64(raw);

        public static readonly Fix64 Zero = new Fix64(0);
        public static readonly Fix64 One = new Fix64(OneRaw);
        public static readonly Fix64 Half = new Fix64(HalfRaw);
        public static readonly Fix64 MaxValue = new Fix64(long.MaxValue);
        public static readonly Fix64 MinValue = new Fix64(long.MinValue);

        public static Fix64 FromInt(int value) => new Fix64((long)value << FractionalBits);

        /// <summary>
        /// Authoring only (constants, config, editor input). Never call this from inside a tick:
        /// float literals are fine, but keeping float out of the simulation keeps it provably exact.
        /// </summary>
        public static Fix64 FromFloat(float value) => new Fix64((long)(value * OneRaw));

        public static Fix64 FromDouble(double value) => new Fix64((long)(value * OneRaw));

        /// <summary>Presentation only (rendering, logs). Never feed the result back into the sim.</summary>
        public float ToFloat() => (float)Raw / OneRaw;

        public double ToDouble() => (double)Raw / OneRaw;

        public int ToInt() => (int)(Raw >> FractionalBits);

        public static Fix64 operator +(Fix64 a, Fix64 b) => new Fix64(a.Raw + b.Raw);

        public static Fix64 operator -(Fix64 a, Fix64 b) => new Fix64(a.Raw - b.Raw);

        public static Fix64 operator -(Fix64 a) => new Fix64(-a.Raw);

        /// <summary>
        /// 64x64 -> 64 multiply keeping the high bits, by 32-bit limb decomposition
        /// (a.Raw * b.Raw would overflow long, and .NET Standard 2.1 has no Int128).
        /// Multiplies magnitudes and applies the sign last, so truncation is toward zero and
        /// (-a)*b == -(a*b) holds exactly. Signed limbs would truncate toward -infinity instead,
        /// making the solver behave a hair differently in mirrored directions.
        /// </summary>
        public static Fix64 operator *(Fix64 a, Fix64 b)
        {
            long xl = a.Raw;
            long yl = b.Raw;

            bool negative = (xl ^ yl) < 0;

            ulong x = Magnitude(xl);
            ulong y = Magnitude(yl);

            ulong xlo = x & 0x00000000FFFFFFFF;
            ulong xhi = x >> FractionalBits;
            ulong ylo = y & 0x00000000FFFFFFFF;
            ulong yhi = y >> FractionalBits;

            unchecked
            {
                ulong product = (xlo * ylo >> FractionalBits)
                                + xlo * yhi
                                + xhi * ylo
                                + (xhi * yhi << FractionalBits);

                long signed = (long)product;
                return new Fix64(negative ? -signed : signed);
            }
        }

        private static ulong Magnitude(long value)
        {
            // long.MinValue negates to itself; the cast still yields the correct magnitude.
            unchecked { return (ulong)(value < 0 ? -value : value); }
        }

        public static Fix64 operator /(Fix64 a, Fix64 b)
        {
            long xl = a.Raw;
            long yl = b.Raw;

            if (yl == 0) throw new DivideByZeroException();

            ulong remainder = (ulong)(xl >= 0 ? xl : -xl);
            ulong divider = (ulong)(yl >= 0 ? yl : -yl);
            ulong quotient = 0UL;
            int bitPos = 64 / 2 + 1;

            // Strip trailing zero nibbles from the divider to save iterations.
            while ((divider & 0xF) == 0 && bitPos >= 4)
            {
                divider >>= 4;
                bitPos -= 4;
            }

            while (remainder != 0 && bitPos >= 0)
            {
                int shift = CountLeadingZeroes(remainder);
                if (shift > bitPos) shift = bitPos;

                remainder <<= shift;
                bitPos -= shift;

                ulong div = remainder / divider;
                remainder %= divider;
                quotient += div << bitPos;

                if (bitPos < 64 && (div & ~(0xFFFFFFFFFFFFFFFFUL >> bitPos)) != 0)
                    return ((xl ^ yl) & long.MinValue) == 0 ? MaxValue : MinValue;

                remainder <<= 1;
                --bitPos;
            }

            ++quotient;
            long result = (long)(quotient >> 1);
            if (((xl ^ yl) & long.MinValue) != 0) result = -result;

            return new Fix64(result);
        }

        /// <summary>Bit-by-bit integer square root; exact and identical on every machine.</summary>
        public static Fix64 Sqrt(Fix64 x)
        {
            long xl = x.Raw;
            if (xl < 0) throw new ArgumentOutOfRangeException(nameof(x), "Sqrt of negative number");

            ulong num = (ulong)xl;
            ulong result = 0UL;
            ulong bit = 1UL << (64 - 2);

            while (bit > num) bit >>= 2;

            for (int i = 0; i < 2; ++i)
            {
                while (bit != 0)
                {
                    if (num >= result + bit)
                    {
                        num -= result + bit;
                        result = (result >> 1) + bit;
                    }
                    else
                    {
                        result >>= 1;
                    }
                    bit >>= 2;
                }

                if (i != 0) continue;

                if (num > (1UL << (64 / 2)) - 1)
                {
                    num -= result;
                    num = (num << (64 / 2)) - 0x80000000UL;
                    result = (result << (64 / 2)) + 0x80000000UL;
                }
                else
                {
                    num <<= 64 / 2;
                    result <<= 64 / 2;
                }

                bit = 1UL << (64 / 2 - 2);
            }

            if (num > result) ++result;

            return new Fix64((long)result);
        }

        private static int CountLeadingZeroes(ulong x)
        {
            int result = 0;
            while ((x & 0xF000000000000000UL) == 0) { result += 4; x <<= 4; }
            while ((x & 0x8000000000000000UL) == 0) { result += 1; x <<= 1; }
            return result;
        }

        public static Fix64 Abs(Fix64 x) => x.Raw < 0 ? new Fix64(-x.Raw) : x;

        public static Fix64 Min(Fix64 a, Fix64 b) => a.Raw < b.Raw ? a : b;

        public static Fix64 Max(Fix64 a, Fix64 b) => a.Raw > b.Raw ? a : b;

        public static Fix64 Clamp(Fix64 value, Fix64 min, Fix64 max) => Min(Max(value, min), max);

        public static bool operator ==(Fix64 a, Fix64 b) => a.Raw == b.Raw;
        public static bool operator !=(Fix64 a, Fix64 b) => a.Raw != b.Raw;
        public static bool operator <(Fix64 a, Fix64 b) => a.Raw < b.Raw;
        public static bool operator >(Fix64 a, Fix64 b) => a.Raw > b.Raw;
        public static bool operator <=(Fix64 a, Fix64 b) => a.Raw <= b.Raw;
        public static bool operator >=(Fix64 a, Fix64 b) => a.Raw >= b.Raw;

        public bool Equals(Fix64 other) => Raw == other.Raw;

        public override bool Equals(object obj) => obj is Fix64 other && Equals(other);

        public override int GetHashCode() => Raw.GetHashCode();

        public int CompareTo(Fix64 other) => Raw.CompareTo(other.Raw);

        public override string ToString() => ToDouble().ToString("F6");
    }
}
