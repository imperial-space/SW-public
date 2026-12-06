using Content.Server.NPC.Components;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.Poise.CombatAim;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCCombatSystem
{
    [Dependency] private readonly AdvancedAttackSystem _advancedAttack = default!;

    private void InitializeMedievalMelee()
    {
        UpdatesBefore.Add(typeof(MedievalCombatAimSystem));
    }

    private bool TryStartMedievalMelee(EntityUid uid, NPCMeleeCombatComponent component,
        EntityUid weaponUid, MeleeWeaponComponent weapon)
    {
        if (!HasComp<NpcMeleeWindupComponent>(uid) ||
            !TryComp<AdvancedLightAttackComponent>(weaponUid, out var attack))
            return false;

        // Configured windups use the actual swing geometry to determine misses.
        bool started;
        if (TryComp<NpcHeavyAttackComponent>(uid, out var heavy) &&
            _advancedAttack.TrySelectNpcHeavyAttack((uid, heavy), _random.NextFloat(0f, 1f), out var baseAttack))
        {
            started = weaponUid == uid &&
                _advancedAttack.TryBeginNpcHeavyAttack((uid, weapon, baseAttack, heavy), component.Target);
        }
        else
        {
            started = _melee.AttemptLightAttack(uid, weaponUid, weapon, component.Target);
        }

        if (started)
            component.PendingLightAttack = (weaponUid, attack.AttackId, component.Target);

        return true;
    }

    internal bool HasCommittedMeleeAttack(EntityUid uid, NPCMeleeCombatComponent component)
        => component.PendingLightAttack is { } pending &&
           TryComp<AdvancedLightAttackComponent>(pending.Weapon, out var attack) &&
           attack.Attacker == uid && attack.AttackId == pending.AttackId &&
           AdvancedAttackSystem.IsPending(attack);

    private bool UpdateMedievalMeleeAim(EntityUid uid, NPCMeleeCombatComponent component,
        EntityQuery<TransformComponent> xformQuery)
    {
        if (component.PendingLightAttack is not { } pending || !HasCommittedMeleeAttack(uid, component))
        {
            component.PendingLightAttack = null;
            return false;
        }

        if (!xformQuery.TryGetComponent(uid, out var xform) || xform.MapID == MapId.Nullspace)
            return true;

        EntityCoordinates coordinates;
        NetEntity? targetNet = null;
        if (xformQuery.TryGetComponent(pending.Target, out var target) &&
            !TerminatingOrDeleted(pending.Target) && target.MapID == xform.MapID)
        {
            targetNet = GetNetEntity(pending.Target);
            coordinates = target.Coordinates;
        }
        else
        {
            // The target is gone. Keep the current heading and let the swing resolve.
            var (position, facing) = _transform.GetWorldPositionRotation(xform);
            coordinates = _transform.ToCoordinates(new MapCoordinates(position + facing.ToWorldVec(), xform.MapID));
        }

        var aim = new AdvancedLightAttackAimEvent(GetNetEntity(pending.Weapon), pending.AttackId, targetNet,
            GetNetCoordinates(coordinates));
        _advancedAttack.TryUpdateAim(uid, aim);
        return true;
    }
}
