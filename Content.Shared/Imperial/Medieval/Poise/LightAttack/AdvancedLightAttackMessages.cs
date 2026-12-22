using Lidgren.Network;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

/// <summary>Aim changes cannot create, complete or accelerate an attack.</summary>
[Serializable, NetSerializable]
public sealed class AdvancedLightAttackAimEvent : EntityEventArgs
{
    public readonly NetEntity Weapon;
    public readonly uint AttackId;
    public readonly NetEntity? Target;
    public readonly NetCoordinates Coordinates;

    public AdvancedLightAttackAimEvent(NetEntity weapon, uint attackId, NetEntity? target, NetCoordinates coordinates)
    {
        Weapon = weapon;
        AttackId = attackId;
        Target = target;
        Coordinates = coordinates;
    }
}

// input carries identity and aim, never client-selected charge strength.
[Serializable, NetSerializable]
public sealed class AdvancedChargedAttackStartEvent(NetEntity weapon, uint attackId, NetCoordinates coordinates) : EntityEventArgs
{
    public readonly NetEntity Weapon = weapon;
    public readonly uint AttackId = attackId;
    public readonly NetCoordinates Coordinates = coordinates;
}

[Serializable, NetSerializable]
public sealed class AdvancedChargedAttackReleaseEvent(NetEntity weapon, uint attackId, NetCoordinates coordinates) : EntityEventArgs
{
    public readonly NetEntity Weapon = weapon;
    public readonly uint AttackId = attackId;
    public readonly NetCoordinates Coordinates = coordinates;
}

[Serializable, NetSerializable]
public sealed class AdvancedFeintInputEvent(NetEntity weapon, uint attackId, bool recommit) : EntityEventArgs
{
    public readonly NetEntity Weapon = weapon;
    public readonly uint AttackId = attackId;
    public readonly bool Recommit = recommit;
}

/// <summary>
/// Visual-only server notification. Its direct NetManager callback intentionally
/// avoids MsgEntity's LastRealTick queue. Revision ordering also covers state
/// updates arriving before notifications and cancellation before start.
/// </summary>
public sealed class MsgAdvancedLightAttackCue : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.EntityEvent;
    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.ReliableUnordered;

    public NetEntity Weapon;
    public NetEntity Attacker;
    public uint AttackId;
    public uint Revision;
    public AdvancedLightAttackPhase Phase;
    public TimeSpan Started;
    public TimeSpan CueStarts;
    public TimeSpan Strikes;
    public TimeSpan ServerRealSample;
    public TimeSpan ServerSimulationSample;
    public bool IsCharged;
    public bool ParryCounterattack;
    public TimeSpan? FeintPauseAt;
    public float? NpcHeavyArc;
    public float? SkillAttackArc;
    public bool SkillWindupOpen;
    public TimeSpan ChargeEnds;
    public TimeSpan MaximumChargeEnd;
    public TimeSpan StrikeCueStarts;
    public AdvancedMeleeVisualState PresentationState;
    public TimeSpan PresentationStrike;
    public AdvancedMeleeVisualData? Presentation;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Weapon = new NetEntity(buffer.ReadInt32());
        Attacker = new NetEntity(buffer.ReadInt32());
        AttackId = buffer.ReadUInt32();
        Revision = buffer.ReadUInt32();
        Phase = (AdvancedLightAttackPhase)buffer.ReadByte();
        Started = TimeSpan.FromTicks(buffer.ReadInt64());
        CueStarts = TimeSpan.FromTicks(buffer.ReadInt64());
        Strikes = TimeSpan.FromTicks(buffer.ReadInt64());
        FeintPauseAt = buffer.ReadBoolean() ? TimeSpan.FromTicks(buffer.ReadInt64()) : null;
        ServerRealSample = TimeSpan.FromTicks(buffer.ReadInt64());
        ServerSimulationSample = TimeSpan.FromTicks(buffer.ReadInt64());
        IsCharged = buffer.ReadBoolean();
        ParryCounterattack = buffer.ReadBoolean();
        NpcHeavyArc = buffer.ReadBoolean() ? buffer.ReadFloat() : null;
        SkillAttackArc = buffer.ReadBoolean() ? buffer.ReadFloat() : null;
        SkillWindupOpen = buffer.ReadBoolean();
        if (IsCharged)
        {
            ChargeEnds = TimeSpan.FromTicks(buffer.ReadInt64());
            MaximumChargeEnd = TimeSpan.FromTicks(buffer.ReadInt64());
            StrikeCueStarts = TimeSpan.FromTicks(buffer.ReadInt64());
        }
        PresentationState = (AdvancedMeleeVisualState)buffer.ReadByte();
        PresentationStrike = TimeSpan.FromTicks(buffer.ReadInt64());
        if (buffer.ReadBoolean())
        {
            Presentation = new AdvancedMeleeVisualData
            {
                WorldOffset = new System.Numerics.Vector2(buffer.ReadFloat(), buffer.ReadFloat()),
                Angle = new Angle(buffer.ReadDouble()),
                Animation = buffer.ReadBoolean() ? buffer.ReadString() : null,
                SwingLeft = buffer.ReadBoolean(),
                SpriteRotation = new Angle(buffer.ReadDouble()),
                Length = buffer.ReadFloat(),
                Offset = buffer.ReadFloat(),
                ContactRange = buffer.ReadFloat(),
                ContactArc = new Angle(buffer.ReadDouble()),
                ContactDirection = new System.Numerics.Vector2(buffer.ReadFloat(), buffer.ReadFloat()),
                ImpactStrength = buffer.ReadFloat(),
                ContactTarget = buffer.ReadBoolean() ? new NetEntity(buffer.ReadInt32()) : null,
            };
        }
        else
            Presentation = null;
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(Weapon.Id);
        buffer.Write(Attacker.Id);
        buffer.Write(AttackId);
        buffer.Write(Revision);
        buffer.Write((byte)Phase);
        buffer.Write(Started.Ticks);
        buffer.Write(CueStarts.Ticks);
        buffer.Write(Strikes.Ticks);
        buffer.Write(FeintPauseAt.HasValue);
        if (FeintPauseAt is { } pauseAt)
            buffer.Write(pauseAt.Ticks);
        buffer.Write(ServerRealSample.Ticks);
        buffer.Write(ServerSimulationSample.Ticks);
        buffer.Write(IsCharged);
        buffer.Write(ParryCounterattack);
        buffer.Write(NpcHeavyArc.HasValue);
        if (NpcHeavyArc is { } heavyArc)
            buffer.Write(heavyArc);
        buffer.Write(SkillAttackArc.HasValue);
        if (SkillAttackArc is { } skillAttackArc)
            buffer.Write(skillAttackArc);
        buffer.Write(SkillWindupOpen);
        if (IsCharged)
        {
            buffer.Write(ChargeEnds.Ticks);
            buffer.Write(MaximumChargeEnd.Ticks);
            buffer.Write(StrikeCueStarts.Ticks);
        }
        buffer.Write((byte)PresentationState);
        buffer.Write(PresentationStrike.Ticks);
        buffer.Write(Presentation != null);
        if (Presentation is { } presentation)
        {
            buffer.Write(presentation.WorldOffset.X);
            buffer.Write(presentation.WorldOffset.Y);
            buffer.Write(presentation.Angle.Theta);
            buffer.Write(presentation.Animation != null);
            if (presentation.Animation != null)
                buffer.Write(presentation.Animation);
            buffer.Write(presentation.SwingLeft);
            buffer.Write(presentation.SpriteRotation.Theta);
            buffer.Write(presentation.Length);
            buffer.Write(presentation.Offset);
            buffer.Write(presentation.ContactRange);
            buffer.Write(presentation.ContactArc.Theta);
            buffer.Write(presentation.ContactDirection.X);
            buffer.Write(presentation.ContactDirection.Y);
            buffer.Write(presentation.ImpactStrength);
            buffer.Write(presentation.ContactTarget.HasValue);
            if (presentation.ContactTarget is { } contactTarget)
                buffer.Write(contactTarget.Id);
        }
    }
}

public sealed class AdvancedLightAttackCueReceivedEvent(MsgAdvancedLightAttackCue message) : EntityEventArgs
{
    public readonly MsgAdvancedLightAttackCue Message = message;
}
