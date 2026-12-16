using Content.Shared.Actions;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Weapons.Melee.Components;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Content.Shared.Weapons.Melee;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

public sealed class EvasiveStepSystem : EntitySystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly SharedStaminaSystem _stamina = default!;
    [Dependency] private readonly AdvancedAttackSystem _advanced = default!;
    [Dependency] private readonly MedievalBlockingSystem _blocking = default!;
    [Dependency] private readonly EvasiveDashSystem _dash = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<EvasiveStepComponent, GetItemActionsEvent>(OnGetItemActions);
        SubscribeLocalEvent<EvasiveStepComponent, CombatSkillUseEvent>(OnUse);
    }

    private void OnGetItemActions(Entity<EvasiveStepComponent> ent, ref GetItemActionsEvent args)
    {
        // The motion component must be present in the authoritative snapshot before the
        // first predicted activation. Grant it together with the item action, not during replay.
        if (_net.IsServer && args.InHands)
            EnsureComp<EvasiveDashMotionComponent>(args.User);
    }

    private void OnUse(Entity<EvasiveStepComponent> ent, ref CombatSkillUseEvent args)
    {
        if (args.Handled || args.Slot != 1 || args.Target is not { } target)
            return;
        var (weapon, skill) = ent;
        var user = args.User;
        var now = _timing.CurTime;
        if (skill.SequenceOwner is { } owner && (owner != user || now >= skill.WindowEnd))
            EndSequence(ent, now >= skill.WindowEnd ? skill.WindowEnd : now);
        if (now < skill.NextUse || skill.StaminaCosts.Length == 0 || skill.Used >= skill.StaminaCosts.Length)
            return;

        if (!TryComp<StaminaComponent>(user, out var stamina) || stamina.Critical ||
            CompOrNull<PoiseComponent>(user)?.HasPoiseBreakPenalties == true ||
            _blocking.HasBlockCommitment(user, now) || _blocking.HasStance(user) ||
            !TryComp<MeleeWeaponComponent>(weapon, out var melee) || melee.NextAttack > now)
            return;

        // Only the selected dagger's own active feint is exempt from attack-commitment restrictions.
        var paused = TryComp<AdvancedLightAttackComponent>(weapon, out var attack) && attack.Attacker == user &&
            (attack.Phase == AdvancedLightAttackPhase.FeintPaused || AdvancedAttackSystem.IsFeintPauseDue(attack, now));
        foreach (var held in _hands.EnumerateHeld(user))
        {
            if (_advanced.IsPending(held) && (held != weapon || !paused))
                return;
        }
        if (_advanced.IsPending(user))
            return;

        var cost = skill.StaminaCosts[skill.Used];
        if (!float.IsFinite(cost) || cost <= 0f || !ValidSettings(skill) ||
            !_dash.TryPrepare(user, target, skill.MaxDistance, skill.DashDuration, out var plan))
            return;

        // Existing stamina expenditure publishes StaminaCostPaidEvent; the combat refund system
        // already handles the armor-specific fraction. Never credit a refund here a second time.
        if (!_stamina.TryTakeStamina(user, cost, out var paid, stamina, ignoreResist: true) || paid.ActualCost <= 0f)
            return;

        _dash.Start(user, weapon, plan);
        if (skill.SequenceOwner == null)
        {
            skill.SequenceOwner = user;
            skill.WindowEnd = now + TimeSpan.FromSeconds(skill.ActivationWindow);
        }
        skill.Used++;
        _advanced.TryExtendSkillFeint(user, weapon, TimeSpan.FromSeconds(skill.FeintPauseExtension),
            skill.DamageBonusPerDash, TimeSpan.FromSeconds(skill.FeintPauseExtension * skill.StaminaCosts.Length),
            skill.DamageBonusPerDash * skill.StaminaCosts.Length);

        if (skill.Used == skill.StaminaCosts.Length)
        {
            EndSequence(ent, now, setActionCooldown: false);
            _actions.SetUseDelay(args.Action, TimeSpan.FromSeconds(skill.Cooldown));
        }
        else
        {
            skill.NextUse = now + TimeSpan.FromSeconds(skill.ActivationInterval);
            _actions.SetUseDelay(args.Action, TimeSpan.FromSeconds(skill.ActivationInterval));
            Dirty(weapon, skill);
        }
        args.Handled = true;
    }

    private static bool ValidSettings(EvasiveStepComponent s) =>
        float.IsFinite(s.MaxDistance) && s.MaxDistance > 0f && s.MaxDistance <= 2f &&
        float.IsFinite(s.DashDuration) && s.DashDuration > 0f &&
        float.IsFinite(s.ActivationInterval) && s.ActivationInterval >= s.DashDuration &&
        float.IsFinite(s.ActivationWindow) && s.ActivationWindow > 0f &&
        float.IsFinite(s.Cooldown) && s.Cooldown >= 0f &&
        float.IsFinite(s.FeintPauseExtension) && s.FeintPauseExtension >= 0f &&
        float.IsFinite(s.DamageBonusPerDash) && s.DamageBonusPerDash >= 0f;

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<EvasiveStepComponent>();
        while (query.MoveNext(out var weapon, out var skill))
        {
            if (skill.SequenceOwner is not { } owner || _net.IsClient && _players.LocalEntity != owner)
                continue;
            if (now >= skill.WindowEnd)
                EndSequence((weapon, skill), skill.WindowEnd);
            else if (_hands.GetActiveItem(owner) != weapon || !_combat.IsInCombatMode(owner) ||
                CompOrNull<PoiseComponent>(owner)?.HasPoiseBreakPenalties == true)
                EndSequence((weapon, skill), now);
        }
    }

    private void EndSequence(Entity<EvasiveStepComponent> ent, TimeSpan start, bool setActionCooldown = true)
    {
        var (weapon, skill) = ent;
        var cooldown = TimeSpan.FromSeconds(skill.Cooldown);
        skill.SequenceOwner = null;
        skill.Used = 0;
        skill.WindowEnd = TimeSpan.Zero;
        skill.NextUse = start + cooldown;
        Dirty(weapon, skill);
        if (setActionCooldown && TryComp<CombatSkillComponent>(weapon, out var actions) && actions.PrimaryActionEntity is { } action)
        {
            _actions.SetUseDelay(action, cooldown);
            _actions.SetCooldown(action, start, skill.NextUse);
        }
    }
}
