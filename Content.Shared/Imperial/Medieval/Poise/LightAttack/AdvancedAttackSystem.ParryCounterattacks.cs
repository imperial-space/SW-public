using Content.Shared.CCVar;
using Content.Shared.MeleeParry;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Configuration;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

public sealed partial class AdvancedAttackSystem
{
    private const float NormalCounterattackWindup = 0.2f;
    private const float HeavyCounterattackWindup = 0.3f;

    [Dependency] private readonly IConfigurationManager _configuration = default!;
    [Dependency] private readonly MeleeParrySystem _parry = default!;

    internal void ReplaceWithParryCounterattacks(EntityUid defender, EntityUid opponent)
    {
        if (!_net.IsServer || !_configuration.GetCVar(CCVars.ParryCounterattacksEnabled))
            return;

        var now = _timing.CurTime;
        var attacks = EntityQueryEnumerator<AdvancedLightAttackComponent, MeleeWeaponComponent>();
        while (attacks.MoveNext(out var weapon, out var attack, out var melee))
        {
            // A feint or a counter already in progress keeps its own timeline.
            if (attack.Attacker != defender || !CanReplaceWithCounterattack(attack) ||
                melee.NextAttack > now || !CanContinue(defender, weapon, melee))
                continue;

            var heavy = attack.IsCharged || attack.NpcHeavyStrike != null;
            var duration = heavy ? HeavyCounterattackWindup : NormalCounterattackWindup;
            attack.ParryCounterattack = true;
            attack.CueStarts = now;
            attack.Strikes = now + TickDuration(duration, _timing.TickRate, _timing.TickPeriod);
            attack.OriginalWindup = duration;
            if (attack.IsCharged)
            {
                attack.ChargeEnds = now;
                attack.StrikeCueStarts = now;
            }

            Publish(weapon, attack, opponent);
        }
    }

    private static bool CanReplaceWithCounterattack(AdvancedLightAttackComponent attack) =>
        attack.SkillAttackSettings is not { SequenceStage: > 0 } &&
        !attack.ParryCounterattack && attack.FeintPauseAt == null && attack.PendingAttack != null &&
        attack.Phase is AdvancedLightAttackPhase.Preparing or AdvancedLightAttackPhase.Windup;

    private bool IsAwaitingCounterattackParry(EntityUid user, AdvancedLightAttackComponent attack)
    {
        if (!CanReplaceWithCounterattack(attack) || !_configuration.GetCVar(CCVars.ParryCounterattacksEnabled))
            return false;

        if (_net.IsClient)
            return _parry.WasParryingAt(user, attack.Strikes) && _timing.CurTime < attack.Strikes + _parry.ConfirmationBuffer;

        var query = new PendingParryCounterattackEvent(user);
        RaiseLocalEvent(ref query);
        return query.Waiting;
    }

    private bool UsesServerSwingCue(EntityUid user, AdvancedLightAttackComponent attack) =>
        attack.ParryCounterattack || _configuration.GetCVar(CCVars.ParryCounterattacksEnabled) &&
        _parry.WasParryingAt(user, attack.Strikes);
}
