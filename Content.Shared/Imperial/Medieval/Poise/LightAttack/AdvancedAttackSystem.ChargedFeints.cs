namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

public sealed partial class AdvancedAttackSystem
{
    private const float ChargedFeintPreparation = 0.100f;
    private const float ChargedFeintSlipFraction = 0.70f;
    private const float ChargedFeintRecommitWindupFraction = 0.65f;
    private const float ChargedFeintMinRecommitWindup = 0.3f;
    private const float ChargedFeintMaxRecommitWindup = 0.6f;
    private const float ChargedFeintHealthBonusRetention = 0.40f;
    private const float ChargedFeintRecommitCostFraction = 0.25f;

    public static bool CanRequestChargedFeint(AdvancedLightAttackComponent attack, TimeSpan now)
        => attack.Phase == AdvancedLightAttackPhase.Windup && attack.SecondaryHeld &&
           !attack.FrozenChargeAt.HasValue && now >= attack.MinimumChargeEnd && now < attack.ChargeEnds;

    private bool ScheduleChargedFeint(EntityUid weapon, AdvancedLightAttackComponent attack)
    {
        var now = _timing.CurTime;
        if (!CanRequestChargedFeint(attack, now))
            return false;

        attack.FrozenChargeAt = now;
        var falseCueStarts = now + TickDuration(ChargedFeintPreparation, _timing.TickRate, _timing.TickPeriod);
        // Maximum charge wins a tie. Its normal release schedule already exists.
        if (falseCueStarts < attack.MaximumChargeEnd)
        {
            attack.ChargeEnds = falseCueStarts;
            attack.StrikeCueStarts = falseCueStarts;
            attack.Strikes = falseCueStarts + TickDuration(attack.OriginalWindup, _timing.TickRate, _timing.TickPeriod);
            var slip = attack.OriginalWindup * ChargedFeintSlipFraction;
            attack.FeintPauseAt = falseCueStarts + TickDuration(slip, _timing.TickRate, _timing.TickPeriod);

            // Keep the full telegraph duration for its fill rate. A false cue has no swing to play.
            attack.PresentationState = AdvancedMeleeVisualState.None;
            attack.Presentation = null;
        }

        Publish(weapon, attack);
        return true;
    }

    private void ScheduleChargedFeintRecommit(AdvancedLightAttackComponent attack)
    {
        var windup = Math.Clamp(attack.OriginalWindup * ChargedFeintRecommitWindupFraction,
            ChargedFeintMinRecommitWindup, ChargedFeintMaxRecommitWindup);
        attack.StrikeCueStarts = attack.CueStarts;
        attack.Strikes = attack.StrikeCueStarts + TickDuration(windup, _timing.TickRate, _timing.TickPeriod);
    }
}
