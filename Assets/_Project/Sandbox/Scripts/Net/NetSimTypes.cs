using Unity.Netcode;
using TW.Sandbox.Sim;

namespace TW.Sandbox.Net
{
    /// <summary>Wire form of <see cref="SimInput"/>. Only raw longs cross the network, never floats.</summary>
    public struct NetSimInput : INetworkSerializable
    {
        public int Tick;
        public long MoveX;
        public long MoveY;
        public long AimX;
        public long AimY;
        public byte Flags;

        private const byte JumpBit = 1;
        private const byte DashBit = 2;
        private const byte FireBit = 4;

        public static NetSimInput From(in SimInput input) => new NetSimInput
        {
            Tick = input.Tick,
            MoveX = input.MoveX.Raw,
            MoveY = input.MoveY.Raw,
            AimX = input.AimX.Raw,
            AimY = input.AimY.Raw,
            Flags = (byte)((input.Jump ? JumpBit : 0) | (input.Dash ? DashBit : 0) | (input.Fire ? FireBit : 0)),
        };

        public SimInput ToSim() => new SimInput
        {
            Tick = Tick,
            MoveX = Fix64.FromRaw(MoveX),
            MoveY = Fix64.FromRaw(MoveY),
            AimX = Fix64.FromRaw(AimX),
            AimY = Fix64.FromRaw(AimY),
            Jump = (Flags & JumpBit) != 0,
            Dash = (Flags & DashBit) != 0,
            Fire = (Flags & FireBit) != 0,
        };

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Tick);
            serializer.SerializeValue(ref MoveX);
            serializer.SerializeValue(ref MoveY);
            serializer.SerializeValue(ref AimX);
            serializer.SerializeValue(ref AimY);
            serializer.SerializeValue(ref Flags);
        }
    }

    /// <summary>
    /// Wire form of one body. Carries the FULL body state, because the client restores a snapshot by
    /// replacing bodies wholesale: any field left out here would be zeroed on the client every snapshot,
    /// which would silently unstick swords, cancel boss attacks and stop enemies steering. Naive on
    /// bandwidth by design (the slice sends everything, uncompressed); the production path is input-only
    /// networking, per the README.
    /// </summary>
    public struct NetSimBody : INetworkSerializable
    {
        public byte Slot;
        public byte Kind;
        public byte ProjKind; // which projectile (view only) - see SimBody.ProjectileKind
        public long PosX, PosY, PosZ;
        public long VelX, VelY, VelZ;
        public long AngX, AngY, AngZ;
        public long Radius;
        public long InvMass;
        public long Restitution;
        public long Friction;
        public int Owner;
        public int Lifetime;

        // Facing (y is always 0), attack cursor, sticky attachment, and enemy steering.
        public long FacingX, FacingZ;
        public int AttackId;
        public int AttackStartTick;
        public ulong AttackHitMask;
        public bool Sticky;
        public int AttachedTo;
        public bool StuckToWorld;
        public long AttachOffX, AttachOffY, AttachOffZ;
        public long BladeDirX, BladeDirY, BladeDirZ;
        public int AttachTicksLeft;
        public bool HasMoveTarget;
        public long MoveTargetX, MoveTargetZ;
        public long MoveSpeed;
        public bool HasFaceTarget;
        public long FaceTargetX, FaceTargetZ;

        // Enemy AI decision state that persists across ticks. ForcedToCircle/CircleOffset are left out on
        // purpose: they are recomputed from scratch every director tick, so sending them would be waste.
        public byte AiState;
        public int AttackCooldown;
        public bool WasAttacking;
        public long PoiseDamage;
        public int StaggerTimer;

        // Body shape, health and gait. All three of GaitPhase/HurtboxId/Health are in the Checksum and are
        // read across ticks, so leaving them off the wire zeroed them on the client every snapshot - which
        // was NOT harmless: the walk clip is distance-matched to GaitPhase (SandboxAnimationDriver), so it
        // snapped back to frame 0 every few ticks and "flickered"; HurtboxId reset to 0 picked the wrong
        // collision shape; and the zeroed GaitPhase/Health made the client's restored state disagree with
        // the server's own checksum, forcing a rollback on EVERY snapshot. MaxHealth is not checksummed but
        // is carried too, or the client's DealDamage no-ops (MaxHealth 0 == invincible) and its predicted
        // Health diverges. With these the snapshot is finally lossless.
        public long Health;
        public long MaxHealth;
        public int HurtboxId;
        public long GaitPhase;

        // Dash stamina - read across ticks and checksummed, so it must ride the snapshot too, or the
        // client's stamina zeros every snapshot and its own dash mispredicts (dash "pulled back").
        public long DashStamina;
        public bool Unarmed;
        public int TargetIndex;
        public int RetargetTimer;
        public long ThreatTotal;
        public long ThreatRecent;
        public int LastThreatTick;

        public static NetSimBody From(int slot, in SimBody body) => new NetSimBody
        {
            Slot = (byte)slot,
            Kind = (byte)body.Kind,
            ProjKind = (byte)body.ProjectileKind,
            PosX = body.Position.X.Raw,
            PosY = body.Position.Y.Raw,
            PosZ = body.Position.Z.Raw,
            VelX = body.Velocity.X.Raw,
            VelY = body.Velocity.Y.Raw,
            VelZ = body.Velocity.Z.Raw,
            AngX = body.AngularVelocity.X.Raw,
            AngY = body.AngularVelocity.Y.Raw,
            AngZ = body.AngularVelocity.Z.Raw,
            Radius = body.Radius.Raw,
            InvMass = body.InvMass.Raw,
            Restitution = body.Restitution.Raw,
            Friction = body.Friction.Raw,
            Owner = body.Owner,
            Lifetime = body.Lifetime,
            FacingX = body.Facing.X.Raw,
            FacingZ = body.Facing.Z.Raw,
            AttackId = body.AttackId,
            AttackStartTick = body.AttackStartTick,
            AttackHitMask = body.AttackHitMask,
            Sticky = body.Sticky,
            AttachedTo = body.AttachedTo,
            StuckToWorld = body.StuckToWorld,
            AttachOffX = body.AttachOffset.X.Raw,
            AttachOffY = body.AttachOffset.Y.Raw,
            AttachOffZ = body.AttachOffset.Z.Raw,
            BladeDirX = body.BladeDirection.X.Raw,
            BladeDirY = body.BladeDirection.Y.Raw,
            BladeDirZ = body.BladeDirection.Z.Raw,
            AttachTicksLeft = body.AttachTicksLeft,
            HasMoveTarget = body.HasMoveTarget,
            MoveTargetX = body.MoveTarget.X.Raw,
            MoveTargetZ = body.MoveTarget.Z.Raw,
            MoveSpeed = body.MoveSpeed.Raw,
            HasFaceTarget = body.HasFaceTarget,
            FaceTargetX = body.FaceTarget.X.Raw,
            FaceTargetZ = body.FaceTarget.Z.Raw,
            AiState = (byte)body.AiState,
            AttackCooldown = body.AttackCooldown,
            WasAttacking = body.WasAttacking,
            PoiseDamage = body.PoiseDamage.Raw,
            StaggerTimer = body.StaggerTimer,
            Health = body.Health.Raw,
            MaxHealth = body.MaxHealth.Raw,
            HurtboxId = body.HurtboxId,
            GaitPhase = body.GaitPhase.Raw,
            DashStamina = body.DashStamina.Raw,
            Unarmed = body.Unarmed,
            TargetIndex = body.TargetIndex,
            RetargetTimer = body.RetargetTimer,
            ThreatTotal = body.ThreatTotal.Raw,
            ThreatRecent = body.ThreatRecent.Raw,
            LastThreatTick = body.LastThreatTick,
        };

        public SimBody ToSim() => new SimBody
        {
            Active = true,
            Kind = (BodyKind)Kind,
            ProjectileKind = (ProjectileKind)ProjKind,
            Position = new FixVector3(Fix64.FromRaw(PosX), Fix64.FromRaw(PosY), Fix64.FromRaw(PosZ)),
            Velocity = new FixVector3(Fix64.FromRaw(VelX), Fix64.FromRaw(VelY), Fix64.FromRaw(VelZ)),
            AngularVelocity = new FixVector3(Fix64.FromRaw(AngX), Fix64.FromRaw(AngY), Fix64.FromRaw(AngZ)),
            Radius = Fix64.FromRaw(Radius),
            InvMass = Fix64.FromRaw(InvMass),
            Restitution = Fix64.FromRaw(Restitution),
            Friction = Fix64.FromRaw(Friction),
            Owner = Owner,
            Lifetime = Lifetime,
            Facing = new FixVector3(Fix64.FromRaw(FacingX), Fix64.Zero, Fix64.FromRaw(FacingZ)),
            AttackId = AttackId,
            AttackStartTick = AttackStartTick,
            AttackHitMask = AttackHitMask,
            Sticky = Sticky,
            AttachedTo = AttachedTo,
            StuckToWorld = StuckToWorld,
            AttachOffset = new FixVector3(Fix64.FromRaw(AttachOffX), Fix64.FromRaw(AttachOffY), Fix64.FromRaw(AttachOffZ)),
            BladeDirection = new FixVector3(Fix64.FromRaw(BladeDirX), Fix64.FromRaw(BladeDirY), Fix64.FromRaw(BladeDirZ)),
            AttachTicksLeft = AttachTicksLeft,
            HasMoveTarget = HasMoveTarget,
            MoveTarget = new FixVector3(Fix64.FromRaw(MoveTargetX), Fix64.Zero, Fix64.FromRaw(MoveTargetZ)),
            MoveSpeed = Fix64.FromRaw(MoveSpeed),
            HasFaceTarget = HasFaceTarget,
            FaceTarget = new FixVector3(Fix64.FromRaw(FaceTargetX), Fix64.Zero, Fix64.FromRaw(FaceTargetZ)),
            AiState = (EnemyState)AiState,
            AttackCooldown = AttackCooldown,
            WasAttacking = WasAttacking,
            PoiseDamage = Fix64.FromRaw(PoiseDamage),
            StaggerTimer = StaggerTimer,
            Health = Fix64.FromRaw(Health),
            MaxHealth = Fix64.FromRaw(MaxHealth),
            HurtboxId = HurtboxId,
            GaitPhase = Fix64.FromRaw(GaitPhase),
            DashStamina = Fix64.FromRaw(DashStamina),
            Unarmed = Unarmed,
            TargetIndex = TargetIndex,
            RetargetTimer = RetargetTimer,
            ThreatTotal = Fix64.FromRaw(ThreatTotal),
            ThreatRecent = Fix64.FromRaw(ThreatRecent),
            LastThreatTick = LastThreatTick,
        };

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Slot);
            serializer.SerializeValue(ref Kind);
            serializer.SerializeValue(ref ProjKind);
            serializer.SerializeValue(ref PosX);
            serializer.SerializeValue(ref PosY);
            serializer.SerializeValue(ref PosZ);
            serializer.SerializeValue(ref VelX);
            serializer.SerializeValue(ref VelY);
            serializer.SerializeValue(ref VelZ);
            serializer.SerializeValue(ref AngX);
            serializer.SerializeValue(ref AngY);
            serializer.SerializeValue(ref AngZ);
            serializer.SerializeValue(ref Radius);
            serializer.SerializeValue(ref InvMass);
            serializer.SerializeValue(ref Restitution);
            serializer.SerializeValue(ref Friction);
            serializer.SerializeValue(ref Owner);
            serializer.SerializeValue(ref Lifetime);
            serializer.SerializeValue(ref FacingX);
            serializer.SerializeValue(ref FacingZ);
            serializer.SerializeValue(ref AttackId);
            serializer.SerializeValue(ref AttackStartTick);
            serializer.SerializeValue(ref AttackHitMask);
            serializer.SerializeValue(ref Sticky);
            serializer.SerializeValue(ref AttachedTo);
            serializer.SerializeValue(ref StuckToWorld);
            serializer.SerializeValue(ref AttachOffX);
            serializer.SerializeValue(ref AttachOffY);
            serializer.SerializeValue(ref AttachOffZ);
            serializer.SerializeValue(ref BladeDirX);
            serializer.SerializeValue(ref BladeDirY);
            serializer.SerializeValue(ref BladeDirZ);
            serializer.SerializeValue(ref AttachTicksLeft);
            serializer.SerializeValue(ref HasMoveTarget);
            serializer.SerializeValue(ref MoveTargetX);
            serializer.SerializeValue(ref MoveTargetZ);
            serializer.SerializeValue(ref MoveSpeed);
            serializer.SerializeValue(ref HasFaceTarget);
            serializer.SerializeValue(ref FaceTargetX);
            serializer.SerializeValue(ref FaceTargetZ);
            serializer.SerializeValue(ref AiState);
            serializer.SerializeValue(ref AttackCooldown);
            serializer.SerializeValue(ref WasAttacking);
            serializer.SerializeValue(ref PoiseDamage);
            serializer.SerializeValue(ref StaggerTimer);
            serializer.SerializeValue(ref Health);
            serializer.SerializeValue(ref MaxHealth);
            serializer.SerializeValue(ref HurtboxId);
            serializer.SerializeValue(ref GaitPhase);
            serializer.SerializeValue(ref DashStamina);
            serializer.SerializeValue(ref Unarmed);
            serializer.SerializeValue(ref TargetIndex);
            serializer.SerializeValue(ref RetargetTimer);
            serializer.SerializeValue(ref ThreatTotal);
            serializer.SerializeValue(ref ThreatRecent);
            serializer.SerializeValue(ref LastThreatTick);
        }
    }
}
