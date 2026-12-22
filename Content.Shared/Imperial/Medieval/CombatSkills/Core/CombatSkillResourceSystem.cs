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
    /// Spend a single resource directly. Mixed costs reserve all resources before
    /// committing any balance so a failed payment spends nothing.
    /// Due natural recovery may be settled while checking Stamina affordability.
    /// </summary>
    public bool TryPay(EntityUid user, CombatSkillResourceCost cost)
    {
        if (!(cost.Stamina >= 0f && cost.Poise >= 0 && cost.Mana >= 0f))
            return false;

        if (!_paying.Add(user))
            return false;

        try
        {
            var hasStamina = cost.Stamina > 0f;
            var hasPoise = cost.Poise > 0;
            var hasMana = cost.Mana > 0f;

            // Один ресурс списываем сразу. Для нескольких ресурсов сохраняем общую проверку и оплату.
            switch (hasStamina, hasPoise, hasMana)
            {
                case (false, false, false):
                    return true;
                case (true, false, false):
                    // TryTakeStamina can succeed without a stamina component or after cancellation.
                    return _stamina.TryTakeStamina(user, cost.Stamina, out var paid, ignoreResist: true, log: false)
                        && paid.ActualCost > 0f;
                case (false, true, false):
                    return _poise.TrySpendPoise(user, cost.Poise);
                case (false, false, true):
                    return _mana.TrySpendMana(user, cost.Mana);
            }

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
