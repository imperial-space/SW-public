using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Map;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

public sealed partial class AdvancedAttackSystem
{
    /// <summary>
    /// Starts a normal Advanced Combat light-attack timeline using statistics supplied by a skill.
    /// Core owns the settings and policy; Advanced Combat owns scheduling, presentation and hit resolution.
    /// </summary>
    public bool TryBeginSkillAttack(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee,
        EntityCoordinates aim, AdvancedSkillAttackSettings settings, out uint attackId,
        float initialDamageMultiplier = 1f, Func<bool>? commitActivation = null)
    {
        attackId = 0;

        if (TerminatingOrDeleted(user))
            return false;

        if (TerminatingOrDeleted(weapon))
            return false;

        if (settings == null)
            return false;

        if (!settings.IsValid())
            return false;

        if (!IsSkillAttackDamageMultiplierValid(settings, initialDamageMultiplier))
            return false;

        if (!aim.IsValid(EntityManager))
            return false;

        // TryBegin owns the aim, weapon eligibility and normal attack-start checks.
        // Check the duration before that method commits the existing attack state.
        if (!TryGetSkillTickDuration(settings.SequenceStage > 1 ? 0f : InputDelay, out var preparation))
            return false;

        if (!TryGetSkillTickDuration(settings.WindupSeconds, out var windup))
            return false;

        var available = TimeSpan.MaxValue - _timing.CurTime;
        if (preparation > available || windup > available - preparation)
            return false;

        var attack = new LightAttackEvent(null, GetNetEntity(weapon), GetNetCoordinates(aim));
        if (!TryBegin(user, weapon, melee, attack, charged: false, npcHeavy: null,
                skillAttack: settings, initialDamageMultiplier: initialDamageMultiplier, commitActivation: commitActivation))
            return false;

        if (TryComp<AdvancedLightAttackComponent>(weapon, out var component))
            attackId = component.AttackId;
        return attackId != 0;
    }

    /// <summary>Query the existing attack's modification eligibility using its authoritative deadline.</summary>
    public static bool CanModifySkillAttack(AdvancedLightAttackComponent component, TimeSpan now)
    {
        if (component.SkillAttackSettings is not { } settings)
            return false;
        if (component.PendingAttack == null)
            return false;
        if (component.Phase is not (AdvancedLightAttackPhase.Preparing or AdvancedLightAttackPhase.Windup))
            return false;
        if (component.Strikes <= now)
            return false;
        if (IsFeintPauseDue(component, now))
            return false;
        if (settings.ModificationLeadSeconds is not { } lead)
            return true;
        if (!component.SkillWindupOpen || component.FeintPauseAt.HasValue)
            return false;
        return (component.Strikes - now).TotalSeconds >= lead;
    }

    /// <summary>
    /// Updates the existing attack's windup and absolute damage multiplier together.
    /// A zero extension changes only damage. No change is published if validation fails.
    /// </summary>
    public bool TryModifySkillAttack(EntityUid user, EntityUid weapon, uint attackId,
        float windupExtensionSeconds, float damageMultiplier, Func<bool>? commitActivation = null)
    {
        if (!TryComp<AdvancedLightAttackComponent>(weapon, out var component))
            return false;

        if (component.Attacker != user || component.AttackId != attackId)
            return false;

        if (component.SkillAttackSettings is not { } settings)
            return false;

        if (!CanModifySkillAttack(component, _timing.CurTime))
            return false;

        if (!IsSkillAttackDamageMultiplierValid(settings, damageMultiplier))
            return false;

        if (!TryGetSkillTickDuration(windupExtensionSeconds, out var extension))
            return false;

        if (extension > TimeSpan.MaxValue - component.Strikes)
            return false;

        var windup = component.OriginalWindup + (float)extension.TotalSeconds;
        if (!float.IsFinite(windup))
            return false;

        if (commitActivation != null && !commitActivation())
            return false;

        component.OriginalWindup = windup;
        component.Strikes += extension;
        component.SkillAttackDamageMultiplier = damageMultiplier;
        Publish(weapon, component);
        return true;
    }

    // Use the same tick rounding as every other Advanced Combat windup.
    // Validate runtime requests before converting to ticks.
    private bool TryGetSkillTickDuration(float seconds, out TimeSpan duration)
    {
        duration = TimeSpan.Zero;
        if (!float.IsFinite(seconds) || seconds < 0f)
            return false;

        if (_timing.TickRate == 0 || _timing.TickPeriod <= TimeSpan.Zero)
            return false;

        var ticks = (double)MathF.Ceiling(seconds * _timing.TickRate);
        var maxTicks = Math.Min(int.MaxValue, TimeSpan.MaxValue.Ticks / _timing.TickPeriod.Ticks);
        if (!double.IsFinite(ticks) || ticks > maxTicks)
            return false;

        duration = TickDuration(seconds, _timing.TickRate, _timing.TickPeriod);
        return true;
    }

    public AdvancedSkillAttackSettings? GetSkillAttackSettings(EntityUid user, EntityUid weapon)
    {
        if (!TryComp<AdvancedLightAttackComponent>(weapon, out var component))
            return null;

        if (component.Attacker != user)
            return null;

        return component.SkillAttackSettings;
    }

    public float GetSkillAttackDamageMultiplier(EntityUid user, EntityUid weapon)
    {
        if (!TryComp<AdvancedLightAttackComponent>(weapon, out var component))
            return 1f;

        if (component.Attacker != user)
            return 1f;

        if (component.SkillAttackSettings == null)
            return 1f;

        return component.SkillAttackDamageMultiplier;
    }

    private static bool IsSkillAttackDamageMultiplierValid(AdvancedSkillAttackSettings settings, float multiplier)
    {
        if (!float.IsFinite(multiplier))
            return false;

        if (multiplier < 0f)
            return false;

        var totalMultiplier = multiplier * settings.ClickDamageModifier;
        if (!float.IsFinite(totalMultiplier))
            return false;

        foreach (var amount in settings.Damage.DamageDict.Values)
        {
            if (!float.IsFinite(amount.Float() * totalMultiplier))
                return false;
        }

        return true;
    }
}

public sealed class SkillStrikeEvent(EntityUid weapon, uint attackId, int stage, NetCoordinates aim,
    bool executed) : EntityEventArgs
{
    public EntityUid Weapon { get; } = weapon;
    public uint AttackId { get; } = attackId;
    public int Stage { get; } = stage;
    public NetCoordinates Aim { get; } = aim;
    public bool Executed { get; } = executed;
}
