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
        /// Turn toward <paramref name="target"/>. Normalised lerp rather than Slerp: Slerp needs acos
        /// and sin, nlerp needs only sqrt, which IEEE defines exactly. The easing curve differs slightly
        /// from a true Slerp and no player will ever notice.
        /// </summary>
        public FixBasis TurnToward(FixVector3 target, Fix64 t)
        {
            FixVector3 desired = target.Flat;
            if (desired.SqrMagnitude == Fix64.Zero) return this;

            desired = desired.Normalized;

            FixVector3 blended = Forward + (desired - Forward) * t;
            return blended.SqrMagnitude == Fix64.Zero ? this : new FixBasis(blended);
        }

        public static readonly FixBasis Identity = new FixBasis(new FixVector3(Fix64.Zero, Fix64.Zero, Fix64.One));
    }
}
