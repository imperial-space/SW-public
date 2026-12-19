using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Blocking;

[Serializable, NetSerializable]
public sealed class MeleeBlockImpactCueEvent(NetEntity defender, NetEntity? item, Angle heading,
    bool active, TimeSpan start, NetEntity? attacker = null, NetEntity? attackWeapon = null, uint attackId = 0) : EntityEventArgs
{
    public readonly NetEntity Defender = defender;
    public readonly NetEntity? Item = item;
    public readonly Angle Heading = heading;
    public readonly bool Active = active;
    public readonly TimeSpan Start = start;
    public readonly NetEntity? Attacker = attacker;
    public readonly NetEntity? AttackWeapon = attackWeapon;
    public readonly uint AttackId = attackId;
}
