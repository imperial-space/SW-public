using Content.Shared.Damage.Systems;
using Content.Shared.Imperial.Medieval.Poise;

namespace Content.Shared.Imperial.Medieval.NPCCombat;

public sealed class NpcMeleeStaminaDamageSystem : EntitySystem
{
    [Dependency] private readonly PoiseSystem _poise = default!;
    [Dependency] private readonly SharedStaminaSystem _stamina = default!;

    /// <summary>
    /// Returns true for opted-in attackers, replacing legacy blunt-based stamina damage.
    /// Call after hit confirmation and before resolving poise damage for this hit.
    /// </summary>
    internal bool TryApply(EntityUid user, EntityUid weapon, EntityUid target, int? poiseDamageOverride)
    {
        if (!TryComp<NpcMeleeStaminaDamageComponent>(user, out var component))
            return false;

        var poiseDamage = poiseDamageOverride ?? _poise.GetMeleePoiseDamage(weapon);
        var staminaDamage = poiseDamage * component.StaminaDamageMultiplier;
        if (float.IsFinite(staminaDamage) && staminaDamage > 0f)
        {
            // An intrinsic melee weapon is the attacker itself. Keep this reference so
            // the existing intact-poise protection recognizes the incoming melee hit.
            _stamina.TakeStaminaDamage(target, staminaDamage, source: user, with: weapon, visual: false);
        }

        return true;
    }
}
