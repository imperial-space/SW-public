using System;
using System.Numerics;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

[Serializable, NetSerializable]
public enum AdvancedMeleeVisualState : byte
{
    None,
    Scheduled,
    Confirmed,
    Cancelled,
}

/// <summary>Presentation snapshot, never permission to attack or apply damage.</summary>
[Serializable, NetSerializable]
public sealed class AdvancedMeleeVisualData : IEquatable<AdvancedMeleeVisualData>
{
    public Vector2 WorldOffset;
    public Angle Angle;
    public string? Animation;
    public bool SwingLeft;
    public Angle SpriteRotation;
    public float Length;
    public float Offset;

    // Presentation-only contact estimate; not a damage specification or permission to hit.
    public float ContactRange;
    public Angle ContactArc;
    public Vector2 ContactDirection;
    public float ImpactStrength;
    public NetEntity? ContactTarget;

    public bool Equals(AdvancedMeleeVisualData? other)
        => other != null && WorldOffset.Equals(other.WorldOffset) && Angle.Equals(other.Angle) &&
           Animation == other.Animation && SwingLeft == other.SwingLeft && SpriteRotation.Equals(other.SpriteRotation) &&
           Length.Equals(other.Length) && Offset.Equals(other.Offset) && ContactRange.Equals(other.ContactRange) &&
           ContactArc.Equals(other.ContactArc) && ContactDirection.Equals(other.ContactDirection) &&
           ImpactStrength.Equals(other.ImpactStrength) && ContactTarget == other.ContactTarget;

    public override bool Equals(object? obj) => obj is AdvancedMeleeVisualData other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(
        HashCode.Combine(WorldOffset, Angle, Animation, SwingLeft, SpriteRotation, Length, Offset),
        ContactRange, ContactArc, ContactDirection, ImpactStrength, ContactTarget);
}
