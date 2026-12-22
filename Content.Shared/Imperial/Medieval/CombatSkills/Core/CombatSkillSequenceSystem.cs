using Content.Shared.Actions;
using Content.Shared.CCVar;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

/// <summary>Common predicted skill activation, resource payment, cooldown and interruption lifecycle.</summary>
public sealed class CombatSkillSequenceSystem : EntitySystem
{
    [Dependency] private readonly CombatSkillSystem _skills = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly AdvancedAttackSystem _advanced = default!;
    [Dependency] private readonly MedievalBlockingSystem _blocking = default!;
    [Dependency] private readonly SkillMovementSystem _movement = default!;
    [Dependency] private readonly CombatSkillResourceSystem _resources = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;

    // Recommended time for the finalized schedule to reach observers. This is a
    // diagnostic heuristic, not a guarantee for a particular network connection.
    private const float RecommendedModificationLeadSeconds = 0.25f;
    private const int RecommendedModificationLeadTicks = 2;

    private readonly Dictionary<(EntProtoId Skill, int MaxActivations, float Lead, CombatSkillAttackTiming? Timing),
        TimeSpan> _timingWarnings = new();
    private TimeSpan _lastTimingCheckPeriod;

    public readonly record struct Activation(EntityUid User, EntityUid Action, EntityUid Weapon, EntProtoId SkillId,
        int Index, CombatSkillSequenceSettings Settings, CombatSkillSequenceOptions Options,
        CombatSkillSequenceComponent SequenceConfig, bool MovementSkill, uint PendingAttackId)
    {
        public bool Starting => Index == 0;
    }

    public override void Initialize()
    {
        // Apply interruptions before a due strike can execute on this tick.
        UpdatesBefore.Add(typeof(AdvancedAttackSystem));
        SubscribeLocalEvent<CombatSkillUserComponent, SkillStrikeEvent>(OnStrike);
        SubscribeLocalEvent<CombatSkillUserComponent, CombatSkillInterruptedEvent>(OnInterrupted);
        SubscribeLocalEvent<CombatSkillSequenceStateComponent, ComponentShutdown>(OnSequenceShutdown);
    }

    private bool Simulates(EntityUid user) => !_timing.ApplyingState && !TerminatingOrDeleted(user) &&
        (_net.IsServer || _players.LocalEntity == user);

    private bool CanBeginSequence(EntityUid user, bool movementSkill)
    {
        if (!TryComp<CombatSkillUserComponent>(user, out var state))
            return false;

        // Movement exclusivity is universal. It is independent of the CVar that
        // controls whether movement and non-movement sequences may coexist.
        if (movementSkill && (HasActiveMovementSequence(user) || _movement.IsMoving(user)))
            return false;

        return _config.GetCVar(CCVars.AllowSimultaneousSkillSequences) ||
               state.ActiveSequences == 0 && !_movement.IsMoving(user);
    }

    private bool HasActiveMovementSequence(EntityUid user)
    {
        var query = EntityQueryEnumerator<CombatSkillSequenceStateComponent>();
        while (query.MoveNext(out _, out var state))
        {
            if (state.Active && state.User == user && state.MovementSkill)
                return true;
        }

        return false;
    }

    private void BeginSequence(EntityUid user)
    {
        var state = Comp<CombatSkillUserComponent>(user);
        state.ActiveSequences++;
        Dirty(user, state);
    }

    private void EndSequence(EntityUid user)
    {
        if (!TryComp<CombatSkillUserComponent>(user, out var state))
            return;
        state.ActiveSequences = Math.Max(0, state.ActiveSequences - 1);
        Dirty(user, state);
    }

    public bool TryGetSettings(EntityUid action, EntProtoId skill, out CombatSkillSequenceSettings settings)
        => TryGetSettings(action, skill, out settings, out _);

    public bool TryGetSettings(EntityUid action, EntProtoId skill, out CombatSkillSequenceSettings settings,
        out CombatSkillSequenceOptions options)
    {
        settings = default!;
        options = CombatSkillSequenceOptions.Default;
        if (MetaData(action).EntityPrototype?.ID != skill.Id ||
            !TryComp<CombatSkillSequenceComponent>(action, out var config))
            return false;

        var optionsEvent = new CombatSkillSequenceOptionsEvent(skill);
        RaiseLocalEvent(action, optionsEvent);
        options = optionsEvent.Options;
        if (options.WaitForStrikes && (options.MaxActivations != 1 || options.UseAttackBoundSequence))
            return false;
        WarnAboutTiming(skill, options, optionsEvent.AttackTiming);
        settings = config.GetSettings();
        if (options.UseAttackBoundSequence && !CombatSkillSequenceSettings.ValidSeconds(options.MinimumRemainingWindup))
            return false;
        return settings.IsValid(options.MaxActivations);
    }

    private void WarnAboutTiming(EntProtoId skill, CombatSkillSequenceOptions options, CombatSkillAttackTiming? timing)
    {
        if (!_net.IsServer || !options.UseAttackBoundSequence)
            return;

        var period = _timing.TickPeriod;
        if (period <= TimeSpan.Zero)
            return;

        // Identical configurations are checked once per tick period, not once per player.
        // Changed configuration or a changed tick period permits a fresh diagnostic.
        var lead = options.MinimumRemainingWindup;
        var key = (skill, options.MaxActivations, lead, timing);
        if (_timingWarnings.TryGetValue(key, out var checkedPeriod) && checkedPeriod == period)
            return;
        _timingWarnings[key] = period;

        if (!CombatSkillSequenceSettings.ValidSeconds(lead))
        {
            Log.Warning($"{skill.Id}: invalid minimum remaining windup.");
            return;
        }

        var tick = period.TotalSeconds;
        var recommendedLead = Math.Max(RecommendedModificationLeadSeconds, RecommendedModificationLeadTicks * tick);
        if (lead < recommendedLead)
        {
            Log.Warning($"{skill.Id}: prediction might be inaccurate. Modification lead {lead * 1000:F0} ms " +
                $"at {_timing.TickRate} TPS leaves about {Math.Max(0d, lead - tick) * 1000:F0} ms before network delay.");
        }

        // Skills that do not extend the same attack need no reactivation-window estimate.
        if (options.MaxActivations <= 1 || timing is not { } profile)
            return;

        if (!CombatSkillSequenceSettings.ValidSeconds(profile.InitialWindup) ||
            !CombatSkillSequenceSettings.ValidSeconds(profile.WindupExtension))
        {
            Log.Warning($"{skill.Id}: invalid attack timing for reactivation diagnostics.");
            return;
        }
        if (!CombatSkillSequenceSettings.ValidSeconds(profile.MinimumReactivationDelay))
        {
            Log.Warning($"{skill.Id}: invalid minimum reactivation delay for timing diagnostics.");
            return;
        }

        // Conservative estimate: omit input preparation, round the skill's minimum
        // delay up to a tick, and reserve one tick for input/update ordering.
        var delay = Math.Ceiling(profile.MinimumReactivationDelay / tick) * tick;
        var firstWindow = profile.InitialWindup - lead - delay - tick;
        var repeatWindow = profile.WindupExtension - delay - tick;
        var repeatTooShort = options.MaxActivations > 2 && repeatWindow < tick;
        if (firstWindow < tick || repeatTooShort)
        {
            Log.Warning($"{skill.Id}: insufficient reactivation time at {_timing.TickRate} TPS " +
                $"(first {firstWindow * 1000:F0} ms, repeat {repeatWindow * 1000:F0} ms).");
        }
    }

    private void RecheckTimingWarnings()
    {
        if (!_net.IsServer)
            return;

        var period = _timing.TickPeriod;
        if (period <= TimeSpan.Zero || period == _lastTimingCheckPeriod)
            return;
        _lastTimingCheckPeriod = period;

        // Re-read instantiated skill actions only on a tick-period change. This also
        // covers inactive/disabled actions and uses their current configuration.
        var query = EntityQueryEnumerator<CombatSkillSequenceComponent>();
        while (query.MoveNext(out var action, out _))
        {
            if (MetaData(action).EntityPrototype?.ID is { } id)
                TryGetSettings(action, new EntProtoId(id), out _);
        }
    }

    /// <summary>Core-owned combat-mode gate used before a skill-specific handler is invoked.</summary>
    public bool CanDispatchInCurrentMode(EntityUid user, EntityUid action, EntProtoId skill)
    {
        CombatSkillSequenceOptions options;
        if (TryComp<CombatSkillSequenceStateComponent>(action, out var state) &&
            state.User == user && state.SkillId == skill && state.Active)
        {
            options = state.Options;
        }
        else if (!TryGetSettings(action, skill, out _, out options))
        {
            return false;
        }

        return !options.RequireCombatMode || _combat.IsInCombatMode(user);
    }

    /// <summary>Called once when the player gains (or reacquires) the skill through equipment.</summary>
    public void StartEquipmentCooldown(EntityUid user, EntityUid action, EntProtoId skill,
        EntityUid provider, CombatSkillSequenceSettings settings)
    {
        var state = EnsureComp<CombatSkillSequenceStateComponent>(action);
        state.User = user;
        state.SkillId = skill;
        state.EquipmentProvider = provider;
        if (state.Active)
            End(action, state, _timing.CurTime, CombatSkillEndReason.WeaponUnavailable);
        var now = _timing.CurTime;
        SetCooldown(action, state, now, TimeSpan.FromSeconds(settings.Cooldown));
    }

    /// <summary>Validate before preparing skill-specific effects. This does not spend resources.</summary>
    public bool TryPrepare(CombatSkillUseEvent use, out Activation activation)
    {
        activation = default;
        var user = use.User;
        if (!Simulates(user))
            return false;
        if (MetaData(use.Action).EntityPrototype?.ID != use.SkillId.Id)
            return false;
        if (!_skills.TryResolveProvider(user, use.SkillId, out var slot))
            return false;
        if (!TryComp<CombatSkillSequenceStateComponent>(use.Action, out var state))
            return false;
        if (state.User != user || state.SkillId != use.SkillId)
            return false;
        if (!TryComp<CombatSkillSequenceComponent>(use.Action, out var sequenceConfig))
            return false;

        var weapon = slot.Weapon;
        // Equipment refresh is server-owned. Reject a stale action before it can
        // spend resources or extend an attack using a different weapon.
        if (state.EquipmentProvider != weapon)
            return false;

        var now = _timing.CurTime;
        if (state.Active && CheckEnd(user, state) is { } reason)
            End(use.Action, state, now, reason);
        if (state.Active && HasExpired(state, now))
            End(use.Action, state, state.WindowEnd, CombatSkillEndReason.Expired);

        if (!state.Active && state.IsAttackBound)
        {
            if (TryGetPendingAttack(state, out _))
                return false;
            ClearPendingAttack(use.Action, state);
        }
        if (state.IsAttackBound && !use.ModifiesPendingAttack)
            return false;
        if (state.Active && state.MovementSkill != use.IsMovementSkill)
            return false;
        if (now < state.NextUse || _skills.IsInterrupted(user))
            return false;
        if (_actions.GetAction(use.Action) is not { } action || !_actions.ValidAction(action))
            return false;

        CombatSkillSequenceSettings settings;
        CombatSkillSequenceOptions options;
        if (state.Active)
        {
            settings = state.Settings;
            options = state.Options;
        }
        else if (!CanBeginSequence(user, use.IsMovementSkill) ||
                 !TryGetSettings(use.Action, use.SkillId, out settings, out options))
        {
            return false;
        }

        if (options.RequireCombatMode && !_combat.IsInCombatMode(user))
            return false;
        if (state.Used >= options.MaxActivations)
            return false;
        if (!PassesRestrictions(user, weapon, options, now, state))
            return false;

        activation = new Activation(user, use.Action, weapon, use.SkillId, state.Used, settings, options,
            sequenceConfig, use.IsMovementSkill, state.PendingAttackId);
        return true;
    }

    /// <summary>Call after the skill has validated its target/effect, before executing that effect.</summary>
    public bool TryActivate(Activation activation, CombatSkillUseEvent use)
    {
        // Recheck the provider, sequence, and price; a stale preparation cannot spend a different stage.
        if (use.Handled || activation.User != use.User)
            return false;
        if (activation.Action != use.Action || activation.SkillId != use.SkillId)
            return false;
        if (activation.MovementSkill != use.IsMovementSkill)
            return false;
        if (!TryPrepare(use, out var current))
            return false;
        if (current.Index != activation.Index || current.Weapon != activation.Weapon)
            return false;
        if (current.PendingAttackId != activation.PendingAttackId || current.Options != activation.Options)
            return false;
        if (!ReferenceEquals(current.SequenceConfig, activation.SequenceConfig))
            return false;
        if (!current.Settings.HasSameValues(activation.Settings))
            return false;
        var state = Comp<CombatSkillSequenceStateComponent>(current.Action);
        var cost = current.Settings.GetCost(current.Index);
        var check = new CombatSkillBeforeActivationEvent(current.User, cost);
        RaiseLocalEvent(current.Action, check);
        if (check.Cancelled)
            return false;

        if (!_resources.TryPay(current.User, cost))
            return false;

        var now = _timing.CurTime;
        if (!state.Active)
        {
            state.Settings = current.Settings.Snapshot();
            state.Options = current.Options;
            state.MovementSkill = current.MovementSkill;
            state.WindowEnd = now + TimeSpan.FromSeconds(state.Settings.ActivationWindow);
            state.Active = true;
            BeginSequence(current.User);
        }
        state.Used++;
        use.Handled = true;
        RaiseLocalEvent(current.Action, new CombatSkillActivatedEvent(current.User, current.Index));
        if (state.Options.WaitForStrikes)
        {
            _actions.SetUseDelay(current.Action, TimeSpan.Zero);
            Dirty(current.Action, state);
        }
        else if (state.Used == state.Options.MaxActivations)
        {
            // SharedActionsSystem applies UseDelay after the handled action event returns.
            End(current.Action, state, now, CombatSkillEndReason.Completed, duringAction: true);
        }
        else
        {
            // An attack-bound sequence uses Advanced Combat's deadline, not a second interval.
            var interval = state.IsAttackBound ? TimeSpan.Zero : TimeSpan.FromSeconds(state.Settings.ActivationInterval);
            state.NextUse = now + interval;
            _actions.SetUseDelay(current.Action, interval);
            Dirty(current.Action, state);
        }
        return true;
    }

    /// <summary>Associate a committed sequence with the existing Advanced Combat attack, not a second timeline.</summary>
    public void BindPendingAttack(Activation activation, uint attackId, bool ownsAttack)
    {
        if (!activation.Starting || attackId == 0)
            return;
        if (!TryComp<CombatSkillSequenceStateComponent>(activation.Action, out var state))
            return;
        if (state.User != activation.User)
            return;
        // A one-use attack-bound skill has already entered cooldown in TryActivate.
        // Still keep its outstanding attack reference until Advanced Combat resolves it.
        if (!state.Active && !(ownsAttack && state.Options.UseAttackBoundSequence))
            return;
        if (state.SkillId != activation.SkillId || state.PendingAttackId != 0)
            return;

        state.PendingAttackWeapon = activation.Weapon;
        state.PendingAttackId = attackId;
        state.OwnsPendingAttack = ownsAttack;
        if (state.Active && state.IsAttackBound)
        {
            state.NextUse = _timing.CurTime;
            // The action system applies UseDelay after the handled event returns.
            _actions.SetUseDelay(activation.Action, TimeSpan.Zero);
        }
        Dirty(activation.Action, state);
    }

    private bool PassesRestrictions(EntityUid user, EntityUid weapon, CombatSkillSequenceOptions options,
        TimeSpan now, CombatSkillSequenceStateComponent state)
    {
        if (options.RequireNonCriticalStamina)
        {
            if (!TryComp<StaminaComponent>(user, out var stamina) || stamina.Critical)
                return false;
        }
        if (options.CancelOnPoiseBreak && CompOrNull<PoiseComponent>(user)?.HasPoiseBreakPenalties == true)
            return false;
        if (!options.AllowDuringBlocking && _blocking.HasBlockCommitment(user, now))
            return false;
        if (!options.AllowDuringShieldStance && _blocking.HasStance(user))
            return false;
        if (!options.AllowDuringRecovery)
        {
            if (!TryComp<MeleeWeaponComponent>(weapon, out var melee) || melee.NextAttack > now)
                return false;
        }
        if (options.AllowDuringWindup && options.AllowDuringFeint)
            return true;
        if (!AllowsPending(user, user, weapon, options, now, state))
            return false;
        if (!AllowsPending(user, weapon, weapon, options, now, state))
            return false;
        foreach (var held in _hands.EnumerateHeld(user))
        {
            if (held != weapon && !AllowsPending(user, held, weapon, options, now, state))
                return false;
        }
        return true;
    }

    private bool AllowsPending(EntityUid user, EntityUid pendingWeapon, EntityUid provider,
        CombatSkillSequenceOptions options, TimeSpan now, CombatSkillSequenceStateComponent state)
    {
        if (!TryComp<AdvancedLightAttackComponent>(pendingWeapon, out var attack))
            return true;
        if (!AdvancedAttackSystem.IsPending(attack))
            return true;
        if (attack.Attacker != user)
            return options.AllowDuringWindup;

        var paused = attack.Phase == AdvancedLightAttackPhase.FeintPaused || AdvancedAttackSystem.IsFeintPauseDue(attack, now);
        if (paused)
            return options.AllowDuringFeint && pendingWeapon == provider;
        if (options.AllowDuringWindup)
            return true;
        if (!state.Active || !state.OwnsPendingAttack)
            return false;
        if (pendingWeapon != provider)
            return false;
        if (state.PendingAttackWeapon != pendingWeapon || state.PendingAttackId != attack.AttackId)
            return false;

        // Only the attack already bound to this sequence is exempt from the ordinary windup restriction.
        return attack.SkillAttackSettings != null;
    }

    private CombatSkillEndReason? CheckEnd(EntityUid user, CombatSkillSequenceStateComponent state,
        bool strikeExecuted = false)
    {
        if (_skills.IsInterrupted(user))
            return CombatSkillEndReason.Stunned;
        if (state.Options.RequireCombatMode && !_combat.IsInCombatMode(user))
            return CombatSkillEndReason.CombatModeExited;
        if (!_skills.TryResolveProvider(user, state.SkillId, out var provider))
            return CombatSkillEndReason.WeaponUnavailable;
        if (state.EquipmentProvider != provider.Weapon)
            return CombatSkillEndReason.WeaponUnavailable;
        if (state.PendingAttackWeapon is { } source && source != provider.Weapon)
            return CombatSkillEndReason.WeaponUnavailable;
        if (state.Options.CancelOnPoiseBreak && CompOrNull<PoiseComponent>(user)?.HasPoiseBreakPenalties == true)
            return CombatSkillEndReason.PoiseBroken;
        if (strikeExecuted)
            return null;
        if (state.Options.WaitForStrikes && !state.PendingAttackWeapon.HasValue)
            return CombatSkillEndReason.Cancelled;
        if (state.PendingAttackWeapon.HasValue)
        {
            if (!TryGetPendingAttack(state, out var attack))
                return CombatSkillEndReason.AttackFinished;
            if (state.IsAttackBound && !AdvancedAttackSystem.CanModifySkillAttack(attack, _timing.CurTime))
                return CombatSkillEndReason.AttackModificationDeadline;
        }
        return null;
    }

    private bool TryGetPendingAttack(CombatSkillSequenceStateComponent state, out AdvancedLightAttackComponent attack)
    {
        attack = default!;
        if (state.PendingAttackWeapon is not { } weapon)
            return false;
        if (!TryComp<AdvancedLightAttackComponent>(weapon, out var pending))
            return false;
        if (pending.Attacker != state.User || pending.AttackId != state.PendingAttackId)
            return false;
        if (!AdvancedAttackSystem.IsPending(pending))
            return false;
        attack = pending;
        return true;
    }

    private void ClearPendingAttack(EntityUid action, CombatSkillSequenceStateComponent state)
    {
        state.OwnsPendingAttack = false;
        state.PendingAttackWeapon = null;
        state.PendingAttackId = 0;
        Dirty(action, state);
    }

    private static bool HasExpired(CombatSkillSequenceStateComponent state, TimeSpan now)
        => !state.Options.WaitForStrikes && !state.IsAttackBound && now >= state.WindowEnd;

    private void OnStrike(Entity<CombatSkillUserComponent> ent, ref SkillStrikeEvent args)
    {
        if (!Simulates(ent.Owner))
            return;

        if (ent.Comp.PrimaryAction is { } primary && Matches(primary, ent.Owner, args, out var first))
            AdvanceStrike(primary, first, args);
        else if (ent.Comp.SecondaryAction is { } secondary && Matches(secondary, ent.Owner, args, out var second))
            AdvanceStrike(secondary, second, args);
    }

    private bool Matches(EntityUid action, EntityUid user, SkillStrikeEvent args,
        out CombatSkillSequenceStateComponent state)
    {
        state = default!;
        if (!TryComp<CombatSkillSequenceStateComponent>(action, out var current))
            return false;
        if (!current.Active || !current.Options.WaitForStrikes)
            return false;
        if (current.User != user || current.PendingAttackWeapon != args.Weapon)
            return false;
        state = current;
        return current.PendingAttackId == args.AttackId;
    }

    private void AdvanceStrike(EntityUid action, CombatSkillSequenceStateComponent state, SkillStrikeEvent args)
    {
        var reason = CheckEnd(state.User, state, strikeExecuted: true);
        if (reason.HasValue || !args.Executed)
        {
            End(action, state, _timing.CurTime, reason ?? CombatSkillEndReason.Cancelled);
            return;
        }

        var request = new CombatSkillFollowupEvent(args.Stage);
        RaiseLocalEvent(action, request);
        if (request.Next is not { } next)
        {
            End(action, state, _timing.CurTime, CombatSkillEndReason.Completed);
            return;
        }

        next.SequenceStage = args.Stage + 1;
        if (!TryGetEntity(args.Aim.NetEntity, out _) ||
            !TryComp<MeleeWeaponComponent>(args.Weapon, out var melee) ||
            !_advanced.TryBeginSkillAttack(state.User, args.Weapon, melee, GetCoordinates(args.Aim), next, out var id))
        {
            End(action, state, _timing.CurTime, CombatSkillEndReason.Cancelled);
            return;
        }

        state.PendingAttackId = id;
        Dirty(action, state);
    }

    public override void Update(float frameTime)
    {
        RecheckTimingWarnings();
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CombatSkillSequenceStateComponent>();
        while (query.MoveNext(out var action, out var state))
        {
            if (!Simulates(state.User))
                continue;
            if (!state.Active)
            {
                if (state.IsAttackBound && !TryGetPendingAttack(state, out _))
                    ClearPendingAttack(action, state);
                continue;
            }
            if (CheckEnd(state.User, state) is { } reason)
                End(action, state, now, reason);
            else if (HasExpired(state, now))
                End(action, state, state.WindowEnd, CombatSkillEndReason.Expired);
        }
    }

    private void OnInterrupted(Entity<CombatSkillUserComponent> ent, ref CombatSkillInterruptedEvent args)
    {
        if (!Simulates(ent.Owner))
            return;
        var query = EntityQueryEnumerator<CombatSkillSequenceStateComponent>();
        while (query.MoveNext(out var action, out var state))
        {
            if (state.Active && state.User == ent.Owner)
                End(action, state, _timing.CurTime, CombatSkillEndReason.Stunned);
        }
        // A final-stage dash can outlive its sequence; stun must stop it as well.
        _movement.CancelMotion(ent.Owner);
    }

    private void OnSequenceShutdown(Entity<CombatSkillSequenceStateComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Active && Simulates(ent.Comp.User))
            EndSequence(ent.Comp.User);
    }

    public bool Cancel(EntityUid action)
    {
        if (!TryComp<CombatSkillSequenceStateComponent>(action, out var state) || !state.Active || !Simulates(state.User))
            return false;
        End(action, state, _timing.CurTime, CombatSkillEndReason.Cancelled);
        return true;
    }

    private void End(EntityUid action, CombatSkillSequenceStateComponent state, TimeSpan start,
        CombatSkillEndReason reason, bool duringAction = false)
    {
        if (!state.Active)
            return;
        var used = state.Used;
        var cooldown = TimeSpan.FromSeconds(state.Settings.Cooldown);
        var attackWeapon = state.PendingAttackWeapon;
        var attackId = state.PendingAttackId;
        var ownsAttack = state.OwnsPendingAttack;
        var letsAttackFinish = reason is CombatSkillEndReason.Completed or CombatSkillEndReason.Expired
            or CombatSkillEndReason.AttackModificationDeadline or CombatSkillEndReason.AttackFinished;
        // Cooldown and attack completion are separate. Never clear a still-pending
        // bound attack merely because its last activation was consumed.
        if (!state.IsAttackBound || !letsAttackFinish || reason == CombatSkillEndReason.AttackFinished)
            ClearPendingAttack(action, state);
        state.Active = false;
        state.Used = 0;
        state.MovementSkill = false;
        state.WindowEnd = TimeSpan.Zero;
        EndSequence(state.User);
        if (duringAction)
        {
            state.NextUse = start + cooldown;
            _actions.SetUseDelay(action, cooldown);
            Dirty(action, state);
        }
        else
            SetCooldown(action, state, start, cooldown);

        if (!letsAttackFinish)
        {
            if (TryComp<SkillMovementComponent>(state.User, out var motion) && motion.SkillId == state.SkillId)
            {
                // A skill may permit an already accepted movement to finish after losing its provider.
                if (reason != CombatSkillEndReason.WeaponUnavailable || motion.Flags.HasFlag(SkillMovementFlags.RequireHeldSource))
                    _movement.CancelMotion(state.User);
            }

            // Do not cancel an ordinary weapon feint merely because its augmenting skill ended.
            if (ownsAttack && attackWeapon is { } weapon)
            {
                if (TryComp<AdvancedLightAttackComponent>(weapon, out var attack))
                {
                    if (attack.Attacker == state.User && attack.AttackId == attackId)
                        _advanced.Cancel(weapon, attack);
                }
            }
        }
        RaiseLocalEvent(state.User, new CombatSkillSequenceEndedEvent(action, state.SkillId, used, reason));
    }

    private void SetCooldown(EntityUid action, CombatSkillSequenceStateComponent state, TimeSpan start, TimeSpan cooldown)
    {
        var end = start + cooldown;
        // Equipment changes must never shorten a running cooldown.
        if (state.NextUse > end)
            end = state.NextUse;
        if (_actions.GetAction(action) is { } act && act.Comp.Cooldown is { } existing && existing.End > end)
            end = existing.End;
        state.NextUse = end;
        _actions.SetUseDelay(action, cooldown);
        _actions.SetCooldown(action, start, end);
        Dirty(action, state);
    }
}
