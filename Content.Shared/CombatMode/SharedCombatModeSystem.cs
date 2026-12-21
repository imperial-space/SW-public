using Content.Shared.Actions;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Archery;
using Content.Shared.Imperial.Medieval.CombatSkills;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Robust.Shared.Player;
using Content.Shared.Imperial.Medieval.ChargedAttack;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Imperial.Medieval.Poise.MeleeLockOn;
using Content.Shared.Mind;
using Content.Shared.Mobs.Systems;
using Content.Shared.MouseRotator;
using Content.Shared.Movement.Components;
using Content.Shared.Popups;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared.CombatMode;

public abstract class SharedCombatModeSystem : EntitySystem
{
    [Dependency] private readonly AdvancedAttackSystem _attacks = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] protected readonly IGameTiming Timing = default!;
    [Dependency] private   readonly SharedActionsSystem _actionsSystem = default!;
    [Dependency] private   readonly SharedPopupSystem _popup = default!;
    [Dependency] private   readonly SharedMindSystem  _mind = default!;
    [Dependency] private   readonly SharedAudioSystem _audioSystem = default!;
    [Dependency] private readonly INetManager _netMan = default!; // Imperial medieval edit end
    [Dependency] private   readonly MobStateSystem _mobStateSystem = default!;
    [Dependency] private   readonly ChargedAttackSystem _chargedAttackSystem = default!; // Imperial medieval charge attack
    // Imperial medieval start
    [Dependency] private readonly MeleeLockOnSystem _meleeLockOn = default!;
    // Imperial medieval end

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CombatModeComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<CombatModeComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<CombatModeComponent, ToggleCombatActionEvent>(OnActionPerform);
        SubscribeLocalEvent<CombatModeComponent, ToggleTargetedActionEvent>(OnTargetedAction);
    }

    private void OnMapInit(EntityUid uid, CombatModeComponent component, MapInitEvent args)
    {
        _actionsSystem.AddAction(uid, ref component.CombatToggleActionEntity, component.CombatToggleAction);
        if (component.CombatToggleAction == "ActionCombatModeToggle")
            _actionsSystem.AddAction(uid, ref component.TargetedToggleActionEntity, "ActionTargetedModeToggle");
        _meleeLockOn.OnCombatInitialized(uid);
        component.NextTimeAudioPlay = Timing.CurTime; // Imperial medieval edit
        Dirty(uid, component);
    }

    private void OnShutdown(EntityUid uid, CombatModeComponent component, ComponentShutdown args)
    {
        _actionsSystem.RemoveAction(uid, component.CombatToggleActionEntity);
        _actionsSystem.RemoveAction(uid, component.TargetedToggleActionEntity);
        _meleeLockOn.OnCombatShutdown(uid);

        SetMouseRotatorComponents(uid, false);
    }

    private void OnActionPerform(EntityUid uid, CombatModeComponent component, ToggleCombatActionEvent args)
        => ToggleMode(uid, component, args, false);

    private void OnTargetedAction(EntityUid uid, CombatModeComponent component, ToggleTargetedActionEvent args)
        => ToggleMode(uid, component, args, true);

    public bool IsInStandardCombat(EntityUid user) =>
        TryComp<CombatModeComponent>(user, out var mode) && mode.IsInCombatMode && !mode.IsInTargetedMode;

    public bool IsTargeted(EntityUid? user) =>
        user is { } uid && TryComp<CombatModeComponent>(uid, out var mode) && mode.IsInTargetedMode;

    private void ToggleMode(EntityUid uid, CombatModeComponent component, InstantActionEvent args, bool targeted)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        var exit = component.IsInCombatMode && component.IsInTargetedMode == targeted;
        if (exit && Timing.CurTime >= component.ConfirmCombatExitUntil &&
            TryComp<PoiseComponent>(uid, out var poise) && poise.HasCombatExitPenalty)
        {
            component.ConfirmCombatExitUntil = Timing.CurTime + TimeSpan.FromSeconds(3);
            Dirty(uid, component);
            _popup.PopupClient(Loc.GetString("action-popup-combat-exit-warning"), uid, args.Performer, PopupType.MediumCaution);
            return;
        }

        if (component.IsInCombatMode && !exit && (component.ModeSwitchPending || IsCommitted(uid)))
        {
            component.ModeSwitchPending = !component.ModeSwitchPending;
            Dirty(uid, component);
            var key = component.ModeSwitchPending ? "action-popup-mode-queued" : "action-popup-mode-cancelled";
            _popup.PopupClient(Loc.GetString(key), uid, uid);
            return;
        }

        ApplyMode(uid, component, targeted, exit);
    }

    private bool IsCommitted(EntityUid user)
    {
        if (_attacks.HasPendingMeleeAttack(user) || _attacks.IsRangedWindingUp(user) ||
            CompOrNull<SkillMovementComponent>(user)?.Active == true)
            return true;

        foreach (var held in _hands.EnumerateHeld(user))
        {
            if (TryComp<MedievalBowChargeComponent>(held, out var bow) &&
                (bow.IsCharging || bow.QueuedShot != null))
                return true;
        }

        // A skill can stay bound to a pending strike after its sequence closes or its slot changes.
        foreach (var action in _actionsSystem.GetActions(user))
        {
            if (TryComp<CombatSkillSequenceStateComponent>(action.Owner, out var skill) &&
                skill.User == user && (skill.Active || skill.IsAttackBound))
                return true;
        }
        return false;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<CombatModeComponent>();
        while (query.MoveNext(out var uid, out var mode))
        {
            if (!mode.ModeSwitchPending || _netMan.IsClient && uid != _players.LocalEntity)
                continue;

            if (!mode.IsInCombatMode || _mobStateSystem.IsDead(uid))
            {
                mode.ModeSwitchPending = false;
                Dirty(uid, mode);
                continue;
            }

            if (!IsCommitted(uid))
                ApplyMode(uid, mode, !mode.IsInTargetedMode, false);
        }
    }

    private void ApplyMode(EntityUid uid, CombatModeComponent component, bool targeted, bool exit)
    {
        component.ModeSwitchPending = false;
        component.IsInTargetedMode = targeted && !exit;
        if (component.IsInCombatMode && !exit)
        {
            component.ConfirmCombatExitUntil = TimeSpan.Zero;
            Dirty(uid, component);
            UpdateModeActions(component);
            _chargedAttackSystem.OnCombatModeChanged(uid);
            _meleeLockOn.OnCombatModeChanged(uid, !targeted);
        }
        else
            SetInCombatMode(uid, !exit, component);

        if (component.IsInTargetedMode)
        {
            var ev = new TargetedModeEnteredEvent();
            RaiseLocalEvent(uid, ref ev);
        }

        var msg = component.IsInTargetedMode ? "action-popup-targeted-enabled" :
            component.IsInCombatMode ? "action-popup-combat-enabled" : "action-popup-combat-disabled";
        _popup.PopupClient(Loc.GetString(msg), uid, uid);
    }

    public void SetCanDisarm(EntityUid entity, bool canDisarm, CombatModeComponent? component = null)
    {
        if (!Resolve(entity, ref component))
            return;

        component.CanDisarm = canDisarm;
    }

    public bool IsInCombatMode(EntityUid? entity, CombatModeComponent? component = null)
    {
        return entity != null && Resolve(entity.Value, ref component, false) && component.IsInCombatMode;
    }

    public virtual void SetInCombatMode(EntityUid entity, bool value, CombatModeComponent? component = null)
    {
        if (!Resolve(entity, ref component))
            return;

        if (component.IsInCombatMode == value)
            return;

        var oldValue = component.IsInCombatMode;// Imperial medieval edit

        component.ModeSwitchPending = false;
        component.IsInCombatMode = value;
        if (!value)
            component.IsInTargetedMode = false;
        component.ConfirmCombatExitUntil = TimeSpan.Zero;
        Dirty(entity, component);

        var ev = new CombatModeCheck(oldValue, value);// Imperial medieval edit
        RaiseLocalEvent(entity, ref ev);// Imperial medieval edit

        // Imperial medieval edit start
        if (component.NextTimeAudioPlay < Timing.CurTime && _netMan.IsServer && _mobStateSystem.IsAlive(entity))
        {
            var sound = component.IsInCombatMode ? component.ActivationSound : component.DeactivationSound;
            var audioParams = AudioParams.Default.WithMaxDistance(3).AddVolume(-5f).WithVariation(0.1f);

            _audioSystem.PlayPvs(sound, entity, audioParams);

            component.NextTimeAudioPlay = Timing.CurTime + component.AudioPlayCooldown;
        }

        _chargedAttackSystem.OnCombatModeChanged(entity);
        _meleeLockOn.OnCombatModeChanged(entity, value && !component.IsInTargetedMode);

        // Imperial medieval edit end

        UpdateModeActions(component);

        // Change mouse rotator comps if flag is set
        if (!component.ToggleMouseRotator || IsNpc(entity) && !_mind.TryGetMind(entity, out _, out _))
            return;

        SetMouseRotatorComponents(entity, value);
    }

    private void UpdateModeActions(CombatModeComponent component)
    {
        if (component.CombatToggleActionEntity is { } combat)
            _actionsSystem.SetToggled(combat, component.IsInCombatMode && !component.IsInTargetedMode);
        if (component.TargetedToggleActionEntity is { } targeted)
            _actionsSystem.SetToggled(targeted, component.IsInTargetedMode);
    }

    private void SetMouseRotatorComponents(EntityUid uid, bool value)
    {
        if (value)
        {
            EnsureComp<MouseRotatorComponent>(uid);
            EnsureComp<NoRotateOnMoveComponent>(uid);
        }
        else
        {
            RemComp<MouseRotatorComponent>(uid);
            RemComp<NoRotateOnMoveComponent>(uid);
        }
    }

    // todo: When we stop making fucking garbage abstract shared components, remove this shit too.
    protected abstract bool IsNpc(EntityUid uid);
}

[ByRefEvent]
public readonly record struct TargetedModeEnteredEvent;

public sealed partial class ToggleTargetedActionEvent : InstantActionEvent { }

public sealed partial class ToggleCombatActionEvent : InstantActionEvent
{

}
