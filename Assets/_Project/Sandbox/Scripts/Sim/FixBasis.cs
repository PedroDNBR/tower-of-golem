namespace TW.Sandbox.Sim
{
    /// <summary>
    /// A yaw-only orientation stored as a unit forward vector instead of an angle.
    ///
    /// This is the whole trick that keeps baked hitboxes deterministic: rotating a local offset by an
    /// *angle* needs sin/cos, and those are not specified by IEEE - every platform's libm rounds them
    /// differently, so the same attack would land in slightly different places on different machines.
    /// Carrying the direction itself reduces the rotation to multiplies and adds.
    /// </summary>
    public readonly struct FixBasis
    {
        /// <summary>Unit vector, y = 0.</summary>
        public readonly FixVector3 Forward;

        public FixBasis(FixVector3 forward)
        {
            FixVector3 flat = forward.Flat;
            Forward = flat.SqrMagnitude == Fix64.Zero
                ? new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.One)
                : flat.Normalized;
        }

        /// <summary>Perpendicular to Forward on the ground plane; free, no trig.</summary>
        public FixVector3 Right => new FixVector3(Forward.Z, Fix64.Zero, -Forward.X);

        /// <summary>Local (right, up, forward) offset into world space.</summary>
        public FixVector3 TransformDirection(FixVector3 local) =>
            Right * local.X + FixVector3.Up * local.Y + Forward * local.Z;

        public FixVector3 TransformPoint(FixVector3 origin, FixVector3 local) =>
            origin + TransformDirection(local);

        /// <summary>
        /// Turn toward <paramref name="target"/> by the fraction <paramref name="t"/> of the angle between
        /// them: a true slerp, like the live boss's Quaternion.Slerp(rotation, target, dt * 10), so the
        /// remaining angle shrinks by the same factor every tick however wide it is. (It was an nlerp,
        /// which turns far slower at wide angles - ~6 deg instead of ~23 on the first tick at 150 deg - and
        /// never turns at all from exactly behind.) The angle maths is the Fix64 series in FixAngles,
        /// deterministic on every peer. At exactly 180 deg it turns counter-clockwise (seen from above).
        /// </summary>
        public FixBasis TurnToward(FixVector3 target, Fix64 t)
        {
            FixVector3 desired = target.Flat;
            if (desired.SqrMagnitude == Fix64.Zero) return this;

            desired = desired.Normalized;
            if (t >= Fix64.One) return new FixBasis(desired);

            Fix64 cos = Forward.X * desired.X + Forward.Z * desired.Z;
            Fix64 sin = Forward.X * desired.Z - Forward.Z * desired.X;
            Fix64 step = FixAngles.Atan2(sin, cos) * t;
            if (step == Fix64.Zero) return this;

            FixAngles.SinCos(step, out Fix64 s, out Fix64 c);
            return new FixBasis(new FixVector3(
                Forward.X * c - Forward.Z * s,
                Fix64.Zero,
                Forward.X * s + Forward.Z * c));
        }

        public static readonly FixBasis Identity = new FixBasis(new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.One));
    }
}
