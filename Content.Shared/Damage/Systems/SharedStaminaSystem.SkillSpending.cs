using Content.Shared.Damage.Components;
using Content.Shared.Damage.Events;

namespace Content.Shared.Damage.Systems;

public abstract partial class SharedStaminaSystem
{
    /// <summary>
    /// A short-lived reservation used only during one synchronous combat-skill
    /// activation. It is deliberately not stored on an entity or networked.
    /// </summary>
    internal readonly record struct SkillStaminaReservation(
        EntityUid Owner,
        StaminaComponent Component,
        float DamageBefore,
        float DamageAfter,
        float ActualCost);

    /// <summary>
    /// Checks affordability and runs the normal voluntary-expenditure cancellation
    /// hook without changing the stamina balance. CanTakeStamina also settles any
    /// Combat Stamina recovery that is already due through StaminaCostCheckEvent.
    /// </summary>
    internal bool TryReserveSkillStamina(
        EntityUid uid,
        float amount,
        out SkillStaminaReservation reservation)
    {
        reservation = default;
        if (!float.IsFinite(amount) || amount <= 0f ||
            !TryComp<StaminaComponent>(uid, out var stamina) || stamina.Critical ||
            !float.IsFinite(stamina.StaminaDamage) || !float.IsFinite(stamina.CritThreshold) ||
            stamina.CritThreshold <= 0f)
        {
            return false;
        }

        // This raises StaminaCostCheckEvent. CombatStaminaSystem uses that hook to
        // advance recovery which is already owed; it does not restart the delay.
        if (!CanTakeStamina(uid, amount, stamina) ||
            !TryComp<StaminaComponent>(uid, out var current) ||
            !ReferenceEquals(current, stamina) || current.Critical)
        {
            return false;
        }

        // Match voluntary melee expenditure: no source/weapon, no incoming
        // resistance, but preserve cancellation from protection/control systems.
        var beforeEvent = new BeforeStaminaDamageEvent(amount) { Expenditure = true };
        RaiseLocalEvent(uid, ref beforeEvent);
        if (beforeEvent.Cancelled ||
            !TryComp<StaminaComponent>(uid, out current) ||
            !ReferenceEquals(current, stamina) || current.Critical)
        {
            return false;
        }

        var before = current.StaminaDamage;
        var after = before + amount;
        if (!float.IsFinite(before) || before < 0f || !float.IsFinite(after) || after <= before ||
            !float.IsFinite(current.CritThreshold) || after >= current.CritThreshold)
        {
            return false;
        }

        reservation = new SkillStaminaReservation(uid, current, before, after, after - before);
        return true;
    }

    /// <summary>Verifies the reserved balance has not changed before the transaction commits.</summary>
    internal bool IsSkillStaminaReservationCurrent(in SkillStaminaReservation reservation)
    {
        return TryComp<StaminaComponent>(reservation.Owner, out var current) &&
               ReferenceEquals(current, reservation.Component) && !current.Critical &&
               current.StaminaDamage.Equals(reservation.DamageBefore) &&
               float.IsFinite(current.CritThreshold) && reservation.DamageAfter < current.CritThreshold;
    }

    /// <summary>Writes only the resource balance. No events or side effects run in this phase.</summary>
    internal void CommitSkillStamina(in SkillStaminaReservation reservation)
    {
        reservation.Component.StaminaDamage = reservation.DamageAfter;
    }

    /// <summary>Publishes the committed expenditure and preserves ordinary stamina side effects.</summary>
    internal void FinishSkillStamina(in SkillStaminaReservation reservation)
    {
        var uid = reservation.Owner;
        var stamina = reservation.Component;

        var nextUpdate = Timing.CurTime + TimeSpan.FromSeconds(stamina.Cooldown);
        if (stamina.NextUpdate < nextUpdate)
            stamina.NextUpdate = nextUpdate;

        AdjustStatus((uid, stamina));
        UpdateStaminaVisuals((uid, stamina));
        EnsureComp<ActiveStaminaComponent>(uid);
        Dirty(uid, stamina);

        // This is raised only after every resource balance in the skill transaction
        // has been committed. CombatStaminaSystem uses it to create the normal refund.
        var paid = new StaminaCostPaidEvent(reservation.ActualCost);
        RaiseLocalEvent(uid, ref paid);
    }
}
