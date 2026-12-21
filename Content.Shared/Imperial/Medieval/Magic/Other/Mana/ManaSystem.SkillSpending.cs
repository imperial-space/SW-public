namespace Content.Shared.Imperial.Medieval.Magic.Mana;

public sealed partial class ManaSystem
{
    /// <summary>A short-lived reservation for one synchronous combat-skill payment.</summary>
    internal readonly record struct SkillManaReservation(
        EntityUid Owner,
        ManaComponent Component,
        ManaStatsComponent Stats,
        float ManaBefore,
        float ManaAfter,
        float Cost);

    /// <summary>Returns mana not already reserved by an active channeled spell.</summary>
    public float GetAvailableMana(EntityUid uid, ManaComponent? component = null)
    {
        if (!Resolve(uid, ref component, false) || !TryComp<ManaStatsComponent>(uid, out var stats))
            return 0f;

        return TryGetReservedMana(uid, component, stats, out var reserved)
            ? ManaMath.Available(component.Mana, reserved)
            : 0f;
    }

    public bool CanSpendMana(EntityUid uid, float amount, ManaComponent? component = null)
    {
        return amount == 0f || TryReserveSkillMana(uid, amount, out _, component);
    }

    public bool TrySpendMana(EntityUid uid, float amount, ManaComponent? component = null)
    {
        if (amount == 0f)
            return true;

        if (!TryReserveSkillMana(uid, amount, out var payment, component))
            return false;

        ApplyMana(uid, payment.Component, payment.Stats, payment.ManaAfter);
        return true;
    }

    // Prepare a positive cost without changing the balance or creating a spell reservation.
    internal bool TryReserveSkillMana(
        EntityUid uid,
        float amount,
        out SkillManaReservation reservation,
        ManaComponent? component = null)
    {
        reservation = default;
        if (!float.IsFinite(amount) || amount <= 0f)
            return false;

        if (!Resolve(uid, ref component, false) || !TryComp<ManaStatsComponent>(uid, out var stats))
            return false;

        if (!CanPayCost(uid, component, stats, amount, out var reserved))
            return false;

        var before = component.Mana;
        // Floating-point subtraction can round just below the protected balance.
        var after = Math.Max(reserved, before - amount);
        // Reject a cost too small to change the floating-point balance.
        if (after >= before)
            return false;

        reservation = new SkillManaReservation(uid, component, stats, before, after, amount);
        return true;
    }

    private bool CanPayCost(EntityUid uid, ManaComponent mana, ManaStatsComponent stats, float cost, out float reserved)
    {
        reserved = 0f;
        if (!CanSimulate(uid) || mana.IsManaCritical)
            return false;

        if (!TryGetReservedMana(uid, mana, stats, out reserved))
            return false;

        return ManaMath.Available(mana.Mana, reserved) >= cost;
    }

    internal bool IsSkillManaReservationCurrent(in SkillManaReservation reservation)
    {
        var uid = reservation.Owner;
        if (!TryComp<ManaComponent>(uid, out var current) || !ReferenceEquals(current, reservation.Component))
            return false;

        if (!TryComp<ManaStatsComponent>(uid, out var stats) || !ReferenceEquals(stats, reservation.Stats))
            return false;

        if (!current.Mana.Equals(reservation.ManaBefore))
            return false;

        return CanPayCost(uid, current, stats, reservation.Cost, out var reserved) &&
               reservation.ManaAfter >= reserved;
    }

    // Commit without callbacks until stamina and poise have also been written.
    internal void CommitSkillMana(in SkillManaReservation reservation)
    {
        SetBalance(reservation.Component, reservation.Stats, reservation.ManaAfter);
    }

    internal void FinishSkillMana(in SkillManaReservation reservation)
    {
        FinishBalanceChange(reservation.Owner, reservation.Component, reservation.Stats, true);
    }

    private bool TryGetReservedMana(EntityUid uid, ManaComponent component, ManaStatsComponent stats, out float reserved)
    {
        reserved = 0f;
        if (!(stats.MaxMana > 0f))
            return false;

        if (!(component.Mana >= 0f && component.Mana <= stats.MaxMana))
            return false;

        if (!TryComp<ManaReservationComponent>(uid, out var reservations))
            return false;

        reserved = Reserved(reservations);
        return reserved >= 0f && reserved <= component.Mana;
    }
}
