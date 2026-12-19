namespace Content.Shared.Imperial.Medieval.Magic.Mana;

public sealed partial class ManaSystem
{
    /// <summary>A short-lived reservation for one synchronous combat-skill payment.</summary>
    internal readonly record struct SkillManaReservation(
        EntityUid Owner,
        ManaComponent Component,
        float ManaBefore,
        float ManaAfter,
        float Cost);

    /// <summary>Returns mana not already reserved by an active channeled spell.</summary>
    public float GetAvailableMana(EntityUid uid, ManaComponent? component = null)
    {
        return TryGetAvailableMana(uid, component, out var available) ? available : 0f;
    }

    /// <summary>Checks a voluntary mana cost without changing mana or spell reservations.</summary>
    public bool CanSpendMana(EntityUid uid, float amount, ManaComponent? component = null)
    {
        if (!float.IsFinite(amount) || amount < 0f)
            return false;
        if (amount == 0f)
            return true;

        return TryGetAvailableMana(uid, component, out var available) && available >= amount;
    }

    /// <summary>Spends exact mana units without touching regeneration or active spell reservations.</summary>
    public bool TrySpendMana(EntityUid uid, float amount, ManaComponent? component = null)
    {
        if (!float.IsFinite(amount) || amount < 0f)
            return false;
        if (amount == 0f)
            return true;
        if (!Resolve(uid, ref component, false) || !CanSpendMana(uid, amount, component))
            return false;

        return TryChangeMana(uid, component.Mana - amount, component);
    }

    internal bool TryReserveSkillMana(
        EntityUid uid,
        float amount,
        out SkillManaReservation reservation)
    {
        reservation = default;
        if (!float.IsFinite(amount) || amount <= 0f ||
            !TryComp<ManaComponent>(uid, out var mana) ||
            !TryGetAvailableMana(uid, mana, out var available) || available < amount)
        {
            return false;
        }

        var before = mana.Mana;
        var after = before - amount;
        if (!float.IsFinite(after) || after < 0f || after >= before)
            return false;

        reservation = new SkillManaReservation(uid, mana, before, after, amount);
        return true;
    }

    internal bool IsSkillManaReservationCurrent(in SkillManaReservation reservation)
    {
        return TryComp<ManaComponent>(reservation.Owner, out var current) &&
               ReferenceEquals(current, reservation.Component) &&
               current.Mana.Equals(reservation.ManaBefore) &&
               CanSpendMana(reservation.Owner, reservation.Cost, current) &&
               (current.Mana - reservation.Cost).Equals(reservation.ManaAfter);
    }

    /// <summary>Writes only the mana balance; dirtying is deferred until every resource commits.</summary>
    internal void CommitSkillMana(in SkillManaReservation reservation)
    {
        reservation.Component.Mana = reservation.ManaAfter;
    }

    internal void FinishSkillMana(in SkillManaReservation reservation)
    {
        Dirty(reservation.Owner, reservation.Component);
    }

    private bool TryGetAvailableMana(EntityUid uid, ManaComponent? component, out float available)
    {
        available = 0f;
        if (!Resolve(uid, ref component, false) ||
            !float.IsFinite(component.Mana) || component.Mana < 0f ||
            !float.IsFinite(component.MaxMana) || component.MaxMana <= 0f || component.Mana > component.MaxMana)
        {
            return false;
        }

        var reserved = 0f;
        foreach (var drain in component.CastedSpells.Values)
        {
            if (!float.IsFinite(drain) || drain < 0f)
                return false;

            reserved += drain;
            if (!float.IsFinite(reserved))
                return false;
        }

        available = component.Mana - reserved;
        return float.IsFinite(available) && available >= 0f;
    }
}
