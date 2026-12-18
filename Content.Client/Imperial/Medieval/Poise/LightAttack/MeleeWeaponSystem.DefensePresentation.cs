using System;
using System.Linq;
using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Client.Weapons.Melee;

public sealed partial class MeleeWeaponSystem
{
    /// <summary>Contact query only. Never calls ResolveLightAttackHit or ResolveHeavyAttackHit.</summary>
    internal MedievalMeleeRaycastContacts? PredictIncomingContact(MsgAdvancedLightAttackCue cue,
        EntityUid attacker, EntityUid weapon, EntityUid defender)
    {
        if (cue.Presentation is not { } data || !float.IsFinite(data.ContactRange) ||
            data.ContactRange <= 0f || !float.IsFinite(data.ContactDirection.X) ||
            !float.IsFinite(data.ContactDirection.Y) || data.ContactDirection.LengthSquared() < 0.000001f ||
            !double.IsFinite(data.ContactArc.Theta) || data.ContactArc.Degrees is < 0 or > 360)
            return null;
        var origin = TransformSystem.GetMapCoordinates(attacker);
        var target = TransformSystem.GetMapCoordinates(defender);
        if (origin.MapId != target.MapId ||
            System.Numerics.Vector2.DistanceSquared(origin.Position, target.Position) >
            MathF.Pow(data.ContactRange + 1f, 2))
            return null;
        var heavy = cue.IsCharged || cue.NpcHeavyArc != null;
        var contacts = ArcRayCast(origin.Position, data.ContactDirection.ToWorldAngle(), data.ContactArc,
            data.ContactRange, origin.MapId, attacker, weapon, heavy);
        if (!contacts.Targets.Contains(defender))
            return null;
        if (!heavy)
            return _advanced.SelectLightContactTarget(attacker, weapon, cue.AttackId, origin, contacts,
                data.ContactTarget) == defender ? contacts : null;
        if (data.ContactTarget is { } locked && GetNetEntity(defender) != locked)
            return null;
        // Match the ordinary maximum-target cutoff approximately; the server remains authoritative.
        return contacts.Targets.Where(uid => HasComp<DamageableComponent>(uid)).Take(MaxTargets).Contains(defender)
            ? contacts : null;
    }
}
