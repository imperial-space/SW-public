using Content.Shared.Damage.Systems;
using Content.Shared.Imperial.Medieval.Magic.Mana;
using Content.Shared.Imperial.Medieval.Poise;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

/// <summary>
/// Coordinates one synchronous, all-or-nothing voluntary resource payment.
/// Existing resource components remain the sole source of truth.
/// </summary>
public sealed class CombatSkillResourceSystem : EntitySystem
{
    [Dependency] private readonly SharedStaminaSystem _stamina = default!;
    [Dependency] private readonly PoiseSystem _poise = default!;
    [Dependency] private readonly ManaSystem _mana = default!;

    // Prevent a resource callback from recursively starting another payment for
    // the same character before the first transaction has finished.
    private readonly HashSet<EntityUid> _paying = new();

    /// <summary>
    /// Reserves every requested resource first, then commits all balances without
    /// raising callbacks between the writes. A failed reservation spends nothing.
    /// Due natural recovery may be settled while checking Stamina affordability.
    /// </summary>
    public bool TryPay(EntityUid user, CombatSkillResourceCost cost)
    {
        if (!float.IsFinite(cost.Stamina) || cost.Stamina < 0f || cost.Poise < 0 ||
            !float.IsFinite(cost.Mana) || cost.Mana < 0f || !_paying.Add(user))
        {
            return false;
        }

        try
        {
            var hasStamina = cost.Stamina > 0f;
            var hasPoise = cost.Poise > 0;
            var hasMana = cost.Mana > 0f;

            var staminaReservation = default(SharedStaminaSystem.SkillStaminaReservation);
            var poiseReservation = default(PoiseSystem.SkillPoiseReservation);
            var manaReservation = default(ManaSystem.SkillManaReservation);

            // Stamina affordability settles already-due Combat Stamina recovery and
            // invokes the ordinary voluntary-expenditure cancellation hook.
            if (hasStamina && !_stamina.TryReserveSkillStamina(user, cost.Stamina, out staminaReservation))
                return false;
            if (hasPoise && !_poise.TryReserveSkillPoise(user, cost.Poise, out poiseReservation))
                return false;
            if (hasMana && !_mana.TryReserveSkillMana(user, cost.Mana, out manaReservation))
                return false;

            // Revalidate every snapshot before the first write. No event is raised
            // between these checks and the commits below.
            if (hasStamina && !_stamina.IsSkillStaminaReservationCurrent(staminaReservation) ||
                hasPoise && !_poise.IsSkillPoiseReservationCurrent(poiseReservation) ||
                hasMana && !_mana.IsSkillManaReservationCurrent(manaReservation))
            {
                return false;
            }

            // Commit phase: direct balance writes only. No callbacks, recovery
            // timers, dirtying, or other resource mutations occur between them.
            if (hasStamina)
                _stamina.CommitSkillStamina(staminaReservation);
            if (hasPoise)
                _poise.CommitSkillPoise(poiseReservation);
            if (hasMana)
                _mana.CommitSkillMana(manaReservation);

            // Publish state and run each resource's ordinary post-payment effects
            // only after every balance has been committed.
            if (hasStamina)
                _stamina.FinishSkillStamina(staminaReservation);
            if (hasPoise)
                _poise.FinishSkillPoise(poiseReservation);
            if (hasMana)
                _mana.FinishSkillMana(manaReservation);

            return true;
        }
        finally
        {
            _paying.Remove(user);
        }
    }
}
