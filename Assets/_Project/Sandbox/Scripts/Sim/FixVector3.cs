using System;

namespace TW.Sandbox.Sim
{
    /// <summary>Vector of <see cref="Fix64"/>. Only +, -, *, / and sqrt are ever used, so it stays exact.</summary>
    public readonly struct FixVector3 : IEquatable<FixVector3>
    {
        public readonly Fix64 X;
        public readonly Fix64 Y;
        public readonly Fix64 Z;

        public FixVector3(Fix64 x, Fix64 y, Fix64 z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static readonly FixVector3 Zero = new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.Zero);
        public static readonly FixVector3 Up = new FixVector3(Fix64.Zero, Fix64.One, Fix64.Zero);

        public static FixVector3 FromFloat(float x, float y, float z) =>
            new FixVector3(Fix64.FromFloat(x), Fix64.FromFloat(y), Fix64.FromFloat(z));

        public static FixVector3 operator +(FixVector3 a, FixVector3 b) =>
            new FixVector3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        public static FixVector3 operator -(FixVector3 a, FixVector3 b) =>
            new FixVector3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        public static FixVector3 operator -(FixVector3 a) => new FixVector3(-a.X, -a.Y, -a.Z);

        public static FixVector3 operator *(FixVector3 a, Fix64 s) =>
            new FixVector3(a.X * s, a.Y * s, a.Z * s);

        public static FixVector3 operator *(Fix64 s, FixVector3 a) => a * s;

        public static FixVector3 operator /(FixVector3 a, Fix64 s) =>
            new FixVector3(a.X / s, a.Y / s, a.Z / s);

        public static Fix64 Dot(FixVector3 a, FixVector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public static FixVector3 Cross(FixVector3 a, FixVector3 b) =>
            new FixVector3(
                a.Y * b.Z - a.Z * b.Y,
                a.Z * b.X - a.X * b.Z,
                a.X * b.Y - a.Y * b.X);

        public Fix64 SqrMagnitude => X * X + Y * Y + Z * Z;

        public Fix64 Magnitude => Fix64.Sqrt(SqrMagnitude);

        /// <summary>Returns zero for a zero-length vector rather than producing a division by zero.</summary>
        public FixVector3 Normalized
        {
            get
            {
                Fix64 magnitude = Magnitude;
                return magnitude == Fix64.Zero ? Zero : this / magnitude;
            }
        }

        public static Fix64 Distance(FixVector3 a, FixVector3 b) => (a - b).Magnitude;

        /// <summary>Horizontal component; the arena is radial around the Y axis.</summary>
        public FixVector3 Flat => new FixVector3(X, Fix64.Zero, Z);

        public bool Equals(FixVector3 other) => X == other.X && Y == other.Y && Z == other.Z;

        public override bool Equals(object obj) => obj is FixVector3 other && Equals(other);

        public override int GetHashCode() => (X.Raw, Y.Raw, Z.Raw).GetHashCode();

        public override string ToString() => $"({X}, {Y}, {Z})";
    }
}
