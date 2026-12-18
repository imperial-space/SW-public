using Content.Shared.Imperial.Medieval.ChargedAttack;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Weapons.Melee;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

public sealed partial class AdvancedAttackSystem
{
    private float GetCommittedStaminaCost(EntityUid user, EntityUid weapon, AdvancedLightAttackComponent attack,
        MeleeWeaponComponent melee)
    {
        var heavy = attack.NpcHeavyStrike != null;
        if (user == weapon && TryComp<NpcPlayerCombatComponent>(user, out var controlled))
            return heavy ? controlled.HeavyAttackStaminaCost : controlled.AttackStaminaCost;

        if (attack.IsCharged && TryComp<ChargedAttackComponent>(weapon, out var charged))
            return GetChargeStaminaCost(weapon, attack, melee, charged);

        if (heavy && CompOrNull<NpcSurvivalComponent>(user)?.UsesAttackStamina != true)
            return 0f;

        return GetStaminaCost(weapon, attack, melee);
    }

    private void PublishNpcDefenseThreat(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee,
        AdvancedLightAttackComponent attack)
    {
        // A held player charge can still move the strike time before the final cue.
        if (attack.IsCharged && _timing.CurTime < attack.StrikeCueStarts)
            return;

        var xform = Transform(user);
        var origin = _transform.GetMapCoordinates(user, xform: xform);
        var heading = _transform.GetWorldRotation(xform);
        var attackType = attack.IsCharged || attack.NpcHeavyStrike != null
            ? NpcMeleeAttackType.Heavy : NpcMeleeAttackType.Normal;
        var threat = new NpcMeleeThreatEvent(user, weapon, attack.AttackId, attack.Strikes, origin, heading,
            attack.NpcHeavyStrike?.Range ?? GetAttackRange(attack, melee),
            attack.NpcHeavyArc ?? GetAttackArc(attack, melee, attack.IsCharged), attackType,
            melee.ParryAble && !attack.ParryCounterattack);
        RaiseLocalEvent(ref threat);
    }
}
