using Content.Shared.CCVar;
using Content.Shared.Imperial.Medieval.Poise.CombatStamina;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

public sealed partial class AdvancedAttackSystem
{
    private const float LightFeintWindupFraction = 0.4f;
    private const float LightFeintMinResumeWindup = 0.3f;
    private const float LightFeintRecommitCostFraction = 0.2f;
    private const float LightFeintMinRecommitCost = 2f;
    private const int MatchingFeintDiagnosticThreshold = 5;

    [Dependency] private readonly CombatStaminaSystem _combatStamina = default!;

    private void OnFeintInput(AdvancedFeintInputEvent message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is { } user)
            TryFeintInput(user, message);
    }

    public bool TryFeintInput(EntityUid user, AdvancedFeintInputEvent input)
    {
        if (!TryGetEntity(input.Weapon, out var requested))
            return false;

        if (!_melee.TryGetWeapon(user, out var weapon, out var melee))
            return false;

        if (requested != weapon)
            return false;

        if (!TryComp<AdvancedLightAttackComponent>(weapon, out var attack))
            return false;

        if (attack.Attacker != user)
            return false;

        if (attack.AttackId != input.AttackId)
            return false;

        if (!IsPending(attack))
            return false;

        if (attack.SkillAttackSettings is { SequenceStage: > 0 })
            return false;

        if (attack.PrimaryHeld)
            return false;
        if (attack.NpcHeavyStrike != null)
            return false;

        if (attack.SkillAttackSettings?.BypassWeaponReadiness != true && melee.NextAttack > _timing.CurTime)
            return false;

        if (!CanContinue(user, weapon, melee, attack.SkillAttackSettings))
            return false;

        attack.PrimaryHeld = true;
        attack.UsesPrimaryLatch = true;
        Dirty(weapon, attack);

        if (!input.Recommit)
        {
            if (attack.IsCharged)
                return ScheduleChargedFeint(weapon, attack);

            if (!ScheduleLightFeint(attack))
                return false;

            if (!AdvanceFeint(user, weapon, attack))
                Publish(weapon, attack);
            return true;
        }

        // Input can arrive at the slip deadline before this tick's attack update runs.
        AdvanceFeint(user, weapon, attack);
        if (attack.Phase != AdvancedLightAttackPhase.FeintPaused)
            return false;

        if (attack.FeintPauseAt is not { } pausedAt)
            return false;

        if (!_blocking.CanStartMeleeAttack(user))
            return false;

        if (!_melee.CheckAdvancedLightAttackAttempt(user, weapon))
            return false;

        var cost = attack.CommittedStamina.ActualCost;
        var fee = attack.IsCharged
            ? cost * ChargedFeintRecommitCostFraction
            : MathF.Max(cost * LightFeintRecommitCostFraction, LightFeintMinRecommitCost);
        if (!_combatStamina.TrySpendFeintRecommit(user, fee))
            return false;

        _blocking.EndBlockForCounterattack(user);
        attack.CueStarts = _timing.CurTime + TickDuration(InputDelay, _timing.TickRate, _timing.TickPeriod);
        if (attack.IsCharged)
            ScheduleChargedFeintRecommit(attack);
        else
            ScheduleLightFeintRecommit(attack, pausedAt);

        attack.Phase = AdvancedLightAttackPhase.Preparing;
        attack.FeintRecommitted = true;
        attack.FeintPauseAt = null;
        var wasCounterattack = attack.ParryCounterattack;
        attack.ParryCounterattack = false;
        attack.PresentationState = AdvancedMeleeVisualState.Scheduled;
        Publish(weapon, attack, includeOwner: wasCounterattack);
        return true;
    }

    private void ScheduleLightFeintRecommit(AdvancedLightAttackComponent attack, TimeSpan pausedAt)
    {
        var remaining = attack.Strikes - pausedAt;
        var minimum = MathF.Max(attack.OriginalWindup * LightFeintWindupFraction, LightFeintMinResumeWindup);
        var minWindup = TickDuration(minimum, _timing.TickRate, _timing.TickPeriod);
        attack.Strikes = attack.CueStarts + (remaining > minWindup ? remaining : minWindup);
    }

    private bool ScheduleLightFeint(AdvancedLightAttackComponent attack)
    {
        var now = _timing.CurTime;
        if (attack.Phase is not (AdvancedLightAttackPhase.Preparing or AdvancedLightAttackPhase.Windup))
            return false;

        if (now < attack.CueStarts)
            return false;

        if (attack.FeintPauseAt.HasValue)
            return false;

        if (attack.FeintRecommitted)
            return false;

        var cap = _configuration.GetCVar(CCVars.LightFeintSlipCap);
        cap = float.IsFinite(cap) ? MathF.Max(0f, cap) : CCVars.LightFeintSlipCap.DefaultValue;
        var slip = MathF.Min(attack.OriginalWindup * LightFeintWindupFraction, cap);
        var pauseAt = now + TickDuration(slip, _timing.TickRate, _timing.TickPeriod);
        // The original strike wins ties with the pause deadline.
        if (pauseAt >= attack.Strikes)
            return false;

        attack.FeintPauseAt = pauseAt;
        return true;
    }

    public static bool IsFeintPauseDue(AdvancedLightAttackComponent attack, TimeSpan now)
    {
        if (attack.Phase != AdvancedLightAttackPhase.Windup)
            return false;

        if (attack.FeintPauseAt is not { } pausedAt)
            return false;

        if (now < pausedAt)
            return false;

        if (attack.IsCharged)
            return true;

        return pausedAt < attack.Strikes;
    }

    /// <summary>Advances a slip or pause and reports whether the attack should stay out of the strike update.</summary>
    private bool AdvanceFeint(EntityUid user, EntityUid weapon, AdvancedLightAttackComponent attack)
    {
        if (attack.FeintPauseAt is not { } pausedAt)
            return false;

        if (IsFeintPauseDue(attack, _timing.CurTime))
        {
            attack.Phase = AdvancedLightAttackPhase.FeintPaused;
            if (_net.IsServer && !attack.IsCharged)
                RecordLightFeint(user, weapon, attack, attack.Strikes - pausedAt);
            _aim.RefreshNpcWindupSpeed(user);
            Publish(weapon, attack);
        }

        if (attack.Phase != AdvancedLightAttackPhase.FeintPaused)
            return false;

        var pauseSeconds = _configuration.GetCVar(CCVars.FeintPauseDuration);
        if (!float.IsFinite(pauseSeconds))
            pauseSeconds = CCVars.FeintPauseDuration.DefaultValue;
        var pauseDuration = TimeSpan.FromSeconds(Math.Clamp((double)pauseSeconds, 0d, int.MaxValue));
        if (_timing.CurTime >= pausedAt + pauseDuration + attack.FeintPauseExtension)
            Cancel(weapon, attack);
        return true;
    }

    /// <summary>Resolve the existing pause at the current tick, including its expiration.</summary>
    public bool TryGetExtendableSkillFeint(EntityUid user, EntityUid weapon, out uint attackId)
    {
        attackId = 0;
        if (!TryComp<AdvancedLightAttackComponent>(weapon, out var attack))
            return false;
        if (attack.Attacker != user || attack.FeintRecommitted)
            return false;
        if (attack.NpcHeavyStrike != null || attack.FeintPauseAt == null)
            return false;
        if (!_melee.IsAdvancedWeaponHeldOrSelected(user, weapon))
            return false;

        AdvanceFeint(user, weapon, attack);
        if (attack.Phase != AdvancedLightAttackPhase.FeintPaused)
            return false;
        attackId = attack.AttackId;
        return attackId != 0;
    }

    /// <summary>Extend only the same unexpired paused attack. Do not move the slip timestamp.</summary>
    public bool TryExtendSkillFeint(EntityUid user, EntityUid weapon, TimeSpan extension, float damageBonus,
        TimeSpan maxExtension, float maxDamageBonus, uint expectedAttackId = 0, Func<bool>? commitActivation = null)
    {
        if (!TryGetExtendableSkillFeint(user, weapon, out var attackId))
            return false;
        if (expectedAttackId != 0 && expectedAttackId != attackId)
            return false;
        var attack = Comp<AdvancedLightAttackComponent>(weapon);
        if (commitActivation != null && !commitActivation())
            return false;

        var extended = attack.FeintPauseExtension + extension;
        attack.FeintPauseExtension = extended < maxExtension ? extended : maxExtension;
        attack.FeintRecommitDamageBonus = MathF.Min(attack.FeintRecommitDamageBonus + damageBonus, maxDamageBonus);
        Dirty(weapon, attack);
        return true;
    }

    /// <summary>Used only while executing the committed melee strike, never for previews or later hit callbacks.</summary>
    public float GetSkillFeintDamageMultiplier(EntityUid user, EntityUid weapon)
    {
        if (!TryComp<AdvancedLightAttackComponent>(weapon, out var attack))
            return 1f;

        if (attack.Attacker != user)
            return 1f;

        if (attack.Phase != AdvancedLightAttackPhase.Recovery)
            return 1f;

        if (!attack.FeintRecommitted)
            return 1f;

        return 1f + attack.FeintRecommitDamageBonus;
    }

    private void RecordLightFeint(EntityUid user, EntityUid weapon, AdvancedLightAttackComponent attack, TimeSpan remaining)
    {
        if (remaining == _timing.TickPeriod)
            Log.Info($"Light feint with one windup tick remaining: {ToPrettyString(user)}, {ToPrettyString(weapon)}, attack {attack.AttackId}.");

        var wielder = EnsureComp<AdvancedLightAttackUserComponent>(user);
        if (wielder.LastFeintRemainder != remaining)
        {
            wielder.LastFeintRemainder = remaining;
            wielder.MatchingFeintCount = 0;
        }

        if (++wielder.MatchingFeintCount == MatchingFeintDiagnosticThreshold)
            Log.Info($"{ToPrettyString(user)} paused {MatchingFeintDiagnosticThreshold} consecutive light feints with {remaining.TotalMilliseconds:F1} ms of windup remaining.");
    }
}
