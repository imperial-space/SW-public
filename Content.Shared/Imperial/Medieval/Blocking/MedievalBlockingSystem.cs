using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.Blocking;
using Content.Shared.CCVar;
using Content.Shared.Climbing.Components;
using Content.Shared.CombatMode;
using Content.Shared.Imperial.Medieval.Poise.CombatAim;
using Content.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Events;
using Content.Shared.FixedPoint;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Input;
using Content.Shared.Inventory;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.MeleeParry.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Sound.Components;
using Content.Shared.Stunnable;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Imperial.Medieval.Parry;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.GameStates;
using Robust.Shared.Input.Binding;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Blocking;

public sealed partial class MedievalBlockingSystem : EntitySystem
{
    [Dependency] private readonly ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly BlockingSystem _blocking = default!;
    [Dependency] private readonly MedievalCombatAimSystem _aim = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly MeleeDefenseInputSystem _defenseInput = default!;
    [Dependency] private readonly FixtureSystem _fixtures = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly AdvancedLightAttackNetwork _cueNetwork = default!;

    private const string StanceFixture = "medieval-shield-stance";
    private const float MeleeBlockGraceSeconds = 0.066f;
    private static readonly TimeSpan ActiveBlockLinger = TimeSpan.FromMilliseconds(100);
    private static readonly SoundSpecifier DefaultWeaponBlockImpactSound = new SoundCollectionSpecifier("MeleeParry");
    private TimeSpan _desyncTolerance;
    private EntityUid? _confirmedAttacker;
    private EntityUid? _confirmedAttackWeapon;
    private uint _confirmedAttackId;
    private bool _directGuardHit;
    private (EntityUid Target, EntityUid? Shooter, MapCoordinates Origin)? _reflectedGuardHit;
    private TimeSpan? _confirmedImpactTime;
    private IReadOnlyDictionary<EntityUid, MedievalBlock?>? _confirmedProfiles;
    private IReadOnlyDictionary<EntityUid, Angle>? _confirmedImpactHeadings;
    private readonly Dictionary<EntityUid, (MedievalBlockActivation Activation, TimeSpan PublishedAt)> _earlyBlockCues = new();
    private readonly List<EntityUid> _expiredBlockCues = new();
    private readonly Dictionary<EntityUid, List<MedievalBlockInputAttempt>> _blockInputHistory = new();
    private readonly List<EntityUid> _expiredBlockHistory = new();

    /// <summary>Monotonic order of accepted block press/release inputs on the server.</summary>
    public long BlockInputOrder { get; private set; }

    public TimeSpan MeleeBlockGrace =>
        AdvancedAttackSystem.TickDuration(MeleeBlockGraceSeconds, _timing.TickRate, _timing.TickPeriod);

    public event Action<EntityUid, MedievalBlockPressedEvent, MedievalBlockActivation?>? BlockInputExecuted;

    public override void Initialize()
    {
        SubscribeAllEvent<MedievalBlockPressedEvent>(OnBlockPressed);
        SubscribeAllEvent<MedievalBlockReleasedEvent>(OnBlockReleased);
        SubscribeLocalEvent<MedievalBlockStateComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
        SubscribeLocalEvent<MedievalBlockStateComponent, AfterAutoHandleStateEvent>(OnState);
        SubscribeLocalEvent<MedievalBlockStateComponent, CombatModeCheck>(OnCombatModeChanged);
        SubscribeLocalEvent<MedievalBlockStateComponent, DamageModifyEvent>(OnDamage);
        SubscribeLocalEvent<MedievalBlockStateComponent, BeforeStaminaDamageEvent>(OnStamina);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        SubscribeLocalEvent<PlayerDetachedEvent>(OnPlayerDetached);
        SubscribeLocalEvent<MeleeImpactSoundEvent>(OnMeleeImpactSound);
        _cueNetwork.BlockCueReceived += OnBlockCue;
        Subs.CVar(_cfg, CCVars.BlockDesyncTolerance, value =>
            _desyncTolerance = MeleeDefenseInputSystem.ClampTolerance(value), true);
        Subs.CVar(_cfg, CCVars.GuardPowerEnabled, _ => ResetGuardPowerMode(), false);
        CommandBinds.Builder
            .Bind(ContentKeyFunctions.MedievalBlock, InputCmdHandler.FromDelegate(PressBlock, ReleaseBlock))
            .Register<MedievalBlockingSystem>();
    }

    public override void Shutdown()
    {
        _cueNetwork.BlockCueReceived -= OnBlockCue;
        _earlyBlockCues.Clear();
        _blockInputHistory.Clear();
        _stanceHistory.Clear();
        CommandBinds.Unregister<MedievalBlockingSystem>();
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        _earlyBlockCues.Clear();
        _blockInputHistory.Clear();
        _stanceHistory.Clear();
        _sentBlockInput = default;
        BlockInputOrder = 0;
    }

    private void OnPlayerDetached(PlayerDetachedEvent args)
    {
        if (_sentBlockInput.User == args.Entity)
            _sentBlockInput = default;

        if (!TryComp<MedievalBlockStateComponent>(args.Entity, out var state))
            return;

        CloseHeldBlockInput(args.Entity, state, _timing.CurTime, _timing.CurTime);
        Changed(args.Entity, state);
    }

    // Physical input survives prediction rollback, including a locally rejected press.
    private (EntityUid User, uint LastId, bool Down) _sentBlockInput;

    private void PressBlock(ICommonSession? session)
    {
        if (!_net.IsClient || session?.AttachedEntity is not { } user)
            return;

        if (GetPotentialActiveItem(user) is not { } item)
            return;

        TryComp<MedievalBlockStateComponent>(user, out var state);
        var cooldown = _defenseInput.CheckCooldown(_timing.CurTime, state?.NextActiveBlockTime ?? TimeSpan.Zero,
            _desyncTolerance);
        if (cooldown.IsOnCooldown && !UsesGuardPower(user))
            return;

        var lastId = state?.LastBlockInputId ?? 0;
        if (_sentBlockInput.User == user && MeleeDefenseInputSystem.IsNewInput(_sentBlockInput.LastId, lastId))
            lastId = _sentBlockInput.LastId;

        _sentBlockInput = (user, MeleeDefenseInputSystem.NextInputId(lastId), true);
        EntityManager.RaisePredictiveEvent(new MedievalBlockPressedEvent
        {
            Item = GetNetEntity(item),
            InputId = _sentBlockInput.LastId,
            InputTick = _timing.CurTick,
        });
    }

    private void ReleaseBlock(ICommonSession? session)
    {
        if (!_net.IsClient || session?.AttachedEntity is not { } user)
            return;

        if (_sentBlockInput.User != user || !_sentBlockInput.Down)
            return;

        var pressId = _sentBlockInput.LastId;
        _sentBlockInput = (user, MeleeDefenseInputSystem.NextInputId(pressId), false);
        EntityManager.RaisePredictiveEvent(new MedievalBlockReleasedEvent
        {
            InputId = _sentBlockInput.LastId,
            PressInputId = pressId,
            InputTick = _timing.CurTick,
        });
    }

    private void OnBlockPressed(MedievalBlockPressedEvent args, EntitySessionEventArgs session)
    {
        if (session.SenderSession.AttachedEntity is not { } user)
            return;

        if (!TryGetEntity(args.Item, out var item))
            return;

        var state = EnsureComp<MedievalBlockStateComponent>(user);
        if (!MeleeDefenseInputSystem.IsNewInput(args.InputId, state.LastBlockInputId))
            return;

        if (!_defenseInput.TryGetInputTime(user, session.SenderSession, args.InputTick, out var pressTime))
            return;

        // A new key-down necessarily follows a key-up. If that earlier release
        // packet was delayed or lost, close the previous held interval here.
        CloseHeldBlockInput(user, state, pressTime, _timing.CurTime);

        // Consume the sequence even when the block is no longer eligible. A later
        // release or press must not allow this rejected input to be replayed.
        state.LastBlockInputId = args.InputId;
        if (!TryStartPlayerBlock(user, item.Value, pressTime, out var activation, args.InputId))
        {
            // Closing the previous hold can change movement and the resource rate
            // even when the new press is rejected.
            Changed(user, state);
            return;
        }

        // TryStartPlayerBlock records held state for both timed and passive-only presses.
        if (activation != null && (_net.IsServer || _timing.IsFirstTimePredicted))
            BlockInputExecuted?.Invoke(user, args, activation);
    }

    private void OnBlockReleased(MedievalBlockReleasedEvent args, EntitySessionEventArgs session)
    {
        if (session.SenderSession.AttachedEntity is not { } user || args.PressInputId == 0)
            return;

        if (args.InputId != MeleeDefenseInputSystem.NextInputId(args.PressInputId))
            return;

        // Also consume a release received before the first press so a delayed
        // press cannot resurrect the already released input.
        var state = EnsureComp<MedievalBlockStateComponent>(user);
        var isNew = MeleeDefenseInputSystem.IsNewInput(args.InputId, state.LastBlockInputId);
        if (!isNew)
        {
            // An older release may correct its own history, but never the current
            // held state. Only allow a bounded, validated original timestamp.
            CorrectHistoricalRelease(user, args, session.SenderSession);
            return;
        }

        if (!_defenseInput.TryGetInputTime(user, session.SenderSession, args.InputTick, out var releaseTime,
                acceptStale: true))
            return;

        state.LastBlockInputId = args.InputId;
        var receivedAt = _timing.CurTime;
        RecordBlockInputRelease(user, args.PressInputId, releaseTime, receivedAt);

        if (state.BlockInputHeld && state.HeldBlockInputId == args.PressInputId)
        {
            ClearHeldBlockInput(state);
        }

        Changed(user, state);
    }

    private void CorrectHistoricalRelease(EntityUid user, MedievalBlockReleasedEvent args, ICommonSession session)
    {
        if (!_net.IsServer || !_blockInputHistory.TryGetValue(user, out var attempts))
            return;

        if (!attempts.Exists(attempt => attempt.InputId == args.PressInputId && attempt.ReleaseTime == null))
            return;

        if (!_defenseInput.TryGetInputTime(user, session, args.InputTick, out var historicalTime,
                historicalRelease: true))
            return;

        RecordBlockInputRelease(user, args.PressInputId, historicalTime, _timing.CurTime);
    }

    public bool TryStartPlayerBlock(EntityUid user, EntityUid item, TimeSpan pressTime, out MedievalBlockActivation? activation, uint inputId = 0)
    {
        activation = null;
        if (_advancedAttack.HasCommittedSkillAttack(user))
            return false;
        if (!SimulatesGuard(user) || GetPotentialActiveItem(user, out var weaponSource) != item)
            return false;

        var profile = (weaponSource ?? ResolveActiveBlock(user, item))?.CreateProfile();
        if (profile == null && !CanToggleIntrinsicStance(user, item))
            return false;

        TryComp<MedievalBlockStateComponent>(user, out var state);
        var cooldown = _defenseInput.CheckCooldown(pressTime, state?.NextActiveBlockTime ?? TimeSpan.Zero,
            _desyncTolerance);
        var guardPower = UsesGuardPower(user);
        if (cooldown.IsOnCooldown && !guardPower)
            return false;

        state ??= EnsureComp<MedievalBlockStateComponent>(user);
        if (profile == null)
            return SetStance(user, item, state.StanceShield != item, pressTime);

        // Only weapons can start passive-only guards during cooldown. A held
        // shield must first commit to an active window.
        if (guardPower && (pressTime < state.NextActiveBlockTime || pressTime < state.ActiveUntil))
            return !IsMedievalShield(item) && TryStartHeldPassiveBlock(user, item, state, pressTime, inputId);

        if (guardPower && state.ActiveItem != null && _timing.CurTime >= state.ActiveUntil)
            EndBlockWindow(user, state, state.ActiveUntil);

        if (!CanStartActiveBlock(user, state, pressTime))
            return false;

        var hasty = _advancedAttack.HasPendingMeleeAttack(user) &&
            !(guardPower && ShieldStanceEnabled(user, state));
        var window = BlockTime(profile.RegularDuration);
        var starts = pressTime;
        if (hasty)
        {
            window *= BlockMultiplier(profile.HastyDurationMultiplier, 0.75f);
            starts += AdvancedAttackSystem.TickDuration(AdvancedAttackSystem.InputDelay, _timing.TickRate, _timing.TickPeriod);
        }

        if (window <= TimeSpan.Zero)
            return false;

        activation = BeginActiveBlock(user, item, state, profile, starts, window, BlockTime(profile.ReuseInterval), hasty, inputId, pressTime);
        if (inputId != 0)
            SetHeldBlockInput(user, state, item, inputId, activation.Value.End);
        if (hasty)
            _advancedAttack.CancelPendingMeleeAttacks(user);
        return true;
    }

    private bool TryStartHeldPassiveBlock(EntityUid user, EntityUid item, MedievalBlockStateComponent state,
        TimeSpan pressTime, uint inputId)
    {
        if (inputId == 0 || IsOffBalanceAt(user, state, _timing.CurTime))
            return false;
        if (IsParryCommitted(user, pressTime))
            return false;

        var starts = pressTime < state.ActiveUntil ? state.ActiveUntil : pressTime;
        _aim.StartGuardAim(user);
        RecordBlockInputAttempt(user, inputId, new MedievalBlockActivation(item, starts, starts),
            pressTime, _timing.CurTime, passiveOnly: true);
        SetHeldBlockInput(user, state, item, inputId, starts);
        if (!ShieldStanceEnabled(user, state))
            _advancedAttack.CancelPendingMeleeAttacks(user);
        return true;
    }

    private void SetHeldBlockInput(EntityUid user, MedievalBlockStateComponent state,
        EntityUid item, uint inputId, TimeSpan passiveFrom)
    {
        state.BlockInputHeld = true;
        state.HeldBlockInputId = inputId;
        state.HeldBlockItem = item;
        state.HeldPassiveFrom = passiveFrom;
        if (UsesGuardPower(user))
            Changed(user, state);
        else
            Dirty(user, state);
    }

    private MedievalBlockActivation BeginActiveBlock(EntityUid user, EntityUid item, MedievalBlockStateComponent state,
        MedievalBlockProfilePrototype profile, TimeSpan starts, TimeSpan window, TimeSpan reuse, bool hasty = false,
        uint inputId = 0, TimeSpan? inputTime = null)
    {
        _aim.StartGuardAim(user);
        state.ActiveItem = item;
        state.VisualItem = item;
        state.BlockDisplayWidth = GetGuardDisplayWidth(user, profile.ArcDegrees);
        state.Hasty = hasty;
        state.ActivationPending = starts > _timing.CurTime;
        state.ActiveFrom = starts;
        state.ActiveUntil = starts + window;
        state.NextActiveBlockTime = starts + (window > reuse ? window : reuse);
        state.BlockMovementMultiplier = profile.MovementMultiplier;
        state.BlockTurningMultiplier = profile.TurningMultiplier;
        state.InterceptedAttack = false;
        state.AwaitingBlockOutcome = false;
        state.PendingMeleeContacts = 0;
        Changed(user, state);

        var activation = new MedievalBlockActivation(item, state.ActiveFrom, state.ActiveUntil, state.Hasty);
        RecordBlockInputAttempt(user, inputId, activation, inputTime ?? starts, _timing.CurTime);
        if (_net.IsServer && activation.End > activation.Start)
        {
            var message = new MsgMedievalBlockCue
            {
                Defender = GetNetEntity(user),
                Item = GetNetEntity(item),
                Start = activation.Start,
                End = activation.End,
                PublishedAt = _timing.CurTime,
                Hasty = activation.Hasty,
            };
            foreach (var recipient in Filter.PvsExcept(user).Recipients)
                _net.ServerSendMessage(message, recipient.Channel);
        }

        return activation;
    }

    private void OnBlockCue(MsgMedievalBlockCue message)
    {
        if (!TryGetEntity(message.Defender, out var user) || SimulatesGuard(user.Value))
            return;

        if (!TryGetEntity(message.Item, out var item) || message.End <= message.Start)
            return;

        if (TryComp<MedievalBlockStateComponent>(user, out var state) && message.Start <= state.ActiveFrom)
            return;

        if (_earlyBlockCues.TryGetValue(user.Value, out var current) && message.PublishedAt <= current.PublishedAt)
            return;

        _earlyBlockCues[user.Value] = (new MedievalBlockActivation(item.Value, message.Start, message.End, message.Hasty), message.PublishedAt);
    }

    public void AddEarlyBlockCueActors(HashSet<EntityUid> actors, TimeSpan observerTime)
    {
        _expiredBlockCues.Clear();
        foreach (var (user, cue) in _earlyBlockCues)
        {
            // The snapshot at the publication time owns the activation and any later changes.
            if (observerTime >= cue.PublishedAt || observerTime >= cue.Activation.End || TerminatingOrDeleted(user))
                _expiredBlockCues.Add(user);
            else if (cue.Activation.CoversMeleeImpact(observerTime, MeleeBlockGrace))
                actors.Add(user);
        }

        foreach (var user in _expiredBlockCues)
            _earlyBlockCues.Remove(user);
    }

    private void RecordBlockInputAttempt(EntityUid user, uint inputId, MedievalBlockActivation activation,
        TimeSpan inputTime, TimeSpan receivedAt, bool passiveOnly = false)
    {
        if (!_net.IsServer)
            return;

        if (!_blockInputHistory.TryGetValue(user, out var attempts))
            _blockInputHistory[user] = attempts = new();

        // A new press proves the previous held input has ended even if its release
        // packet was lost. Use the new press as a conservative upper bound; a later
        // validated release packet may still move that endpoint earlier.
        if (attempts.Count > 0 && attempts[^1].InputId != 0)
            RecordBlockInputRelease(user, attempts[^1].InputId, inputTime, receivedAt, inferred: true);

        var attempt = new MedievalBlockInputAttempt(inputId, activation.Item, activation.Start, activation.End,
            activation.Hasty, receivedAt, ++BlockInputOrder, InputTime: inputTime, PassiveOnly: passiveOnly);
        // NPCs and direct server activations have no held input to release.
        if (inputId == 0)
            attempt = attempt with { ReleaseTime = inputTime, ReleaseReceivedAt = receivedAt, ReleaseOrder = BlockInputOrder };
        attempts.Add(attempt);
    }

    private void InterruptBlockAttempt(EntityUid user, EntityUid item, TimeSpan start, TimeSpan activeEnd)
    {
        if (!_net.IsServer || !_blockInputHistory.TryGetValue(user, out var attempts))
            return;

        for (var i = attempts.Count - 1; i >= 0; i--)
        {
            var attempt = attempts[i];
            if (!attempt.MatchesActivation(item, start))
                continue;

            if (attempt.InterruptedAt == null || activeEnd < attempt.InterruptedAt.Value)
                attempts[i] = attempt.Interrupt(activeEnd, ++BlockInputOrder);
            return;
        }
    }

    private void RecordBlockInputRelease(EntityUid user, uint pressInputId, TimeSpan releaseTime, TimeSpan receivedAt,
        bool inferred = false)
    {
        if (!_net.IsServer || !_blockInputHistory.TryGetValue(user, out var attempts))
            return;

        for (var i = attempts.Count - 1; i >= 0; i--)
        {
            var attempt = attempts[i];
            if (attempt.InputId != pressInputId)
                continue;

            if (releaseTime < (attempt.InputTime ?? attempt.Start))
                return;

            if (inferred)
            {
                if (attempt.InferredReleaseTime is { } existing && existing <= releaseTime)
                    return;
                attempts[i] = attempt with
                {
                    InferredReleaseTime = releaseTime,
                    InferredReleaseReceivedAt = receivedAt,
                    InferredReleaseOrder = ++BlockInputOrder,
                };
            }
            else
            {
                // A real release is immutable; do not let replayed packets
                // repeatedly move it earlier or erase an earlier receipt time.
                if (attempt.ReleaseTime != null)
                    return;

                if (attempt.InferredReleaseTime is { } upper && releaseTime > upper)
                    return;
                attempts[i] = attempt with
                {
                    ReleaseTime = releaseTime,
                    ReleaseReceivedAt = receivedAt,
                    ReleaseOrder = ++BlockInputOrder,
                };
            }
            return;
        }
    }

    private void CloseHeldBlockInput(EntityUid user, MedievalBlockStateComponent state,
        TimeSpan releaseTime, TimeSpan receivedAt)
    {
        if (!state.BlockInputHeld)
            return;

        RecordBlockInputRelease(user, state.HeldBlockInputId, releaseTime, receivedAt, inferred: true);
        ClearHeldBlockInput(state);
    }

    private static void ClearHeldBlockInput(MedievalBlockStateComponent state)
    {
        state.BlockInputHeld = false;
        state.HeldBlockInputId = 0;
        state.HeldBlockItem = null;
        state.HeldPassiveFrom = TimeSpan.Zero;
    }

    private void PruneBlockInputHistory()
    {
        if (!_net.IsServer)
            return;

        // Retain history for the maximum allowed delivery window, even when
        // the confirmation CVar is changed while a hit is pending.
        var ticks = (long)MathF.Ceiling(Content.Shared.MeleeParry.MeleeParrySystem.MaximumConfirmationSeconds * _timing.TickRate);
        var earliest = _timing.CurTime - TimeSpan.FromTicks(ticks * _timing.TickPeriod.Ticks);
        PruneStanceHistory(earliest);
        _expiredBlockHistory.Clear();

        foreach (var (user, attempts) in _blockInputHistory)
        {
            if (TerminatingOrDeleted(user))
            {
                _expiredBlockHistory.Add(user);
                continue;
            }

            attempts.RemoveAll(attempt => attempt.EffectiveEnd < earliest &&
                ((attempt.ReleaseReceivedAt is { } receivedAt && receivedAt < earliest) ||
                 (attempt.InferredReleaseReceivedAt is { } inferredAt && inferredAt < earliest)));
            if (attempts.Count == 0)
                _expiredBlockHistory.Add(user);
        }

        foreach (var user in _expiredBlockHistory)
            _blockInputHistory.Remove(user);
    }

    /// <summary>
    /// Resolves a melee block against the original impact time and the same bounded
    /// receipt deadline used by parry confirmation. Held passive coverage is only
    /// enabled for characters using the Guard Power experiment.
    /// </summary>
    public MedievalBlock? ResolveMeleeBlockAtImpact(EntityUid defender, MedievalBlockContact contact,
        TimeSpan impact, TimeSpan confirmationDeadline, long inputOrder,
        out TimeSpan? activeStart)
    {
        var block = ResolveHistoricalMeleeBlock(defender, contact, impact, confirmationDeadline, inputOrder,
            out activeStart);
        var prepared = PrepareGuardForHit(defender, block, impact);
        if (prepared == null)
            activeStart = null;
        return prepared;
    }

    private MedievalBlock? ResolveHistoricalMeleeBlock(EntityUid defender, MedievalBlockContact contact,
        TimeSpan impact, TimeSpan confirmationDeadline, long inputOrder, out TimeSpan? activeStart)
    {
        var allowPassive = UsesGuardPower(defender);
        activeStart = null;
        if (_net.IsServer && _blockInputHistory.TryGetValue(defender, out var attempts))
        {
            MedievalBlockInputAttempt? graceAttempt = null;
            // A captured active item can differ from the currently selected item
            // (e.g. a hand swap). Keep the original geometry for either case.
            for (var i = attempts.Count - 1; i >= 0; i--)
            {
                var attempt = attempts[i];
                if (attempt.ReceivedAt > confirmationDeadline)
                    continue;

                if (i + 1 < attempts.Count)
                {
                    var next = attempts[i + 1];
                    if (next.ReceivedAt <= confirmationDeadline &&
                        MeleeDefenseInputSystem.IsAtOrBeforeImpact(next.Start, next.InputOrder, impact, inputOrder))
                        continue;
                }

                var captured = attempt.MatchesActivation(contact.CapturedActiveItem, contact.ActiveStart);
                var selected = contact.Item == attempt.Item;
                var held = allowPassive && contact.CapturedHeldItem == attempt.Item;
                if (!captured && !selected && !held)
                    continue;

                var profile = captured ? contact.AtImpact : selected && contact.Covers ? contact.Potential : null;
                if (attempt.IsActiveAt(impact, confirmationDeadline, inputOrder, TimeSpan.Zero, false))
                {
                    // As in live Guard(), a committed active guard supersedes
                    // stance even if this contact is outside its arc/unblockable.
                    if (!contact.Blockable || profile == null)
                        return null;
                    activeStart = attempt.Start;
                    return profile.Value with { Active = true, Hasty = attempt.Hasty, HeldInput = false };
                }

                if (allowPassive && attempt.IsPassiveAt(impact, confirmationDeadline, inputOrder) &&
                    !IsOffBalanceAt(defender, impact))
                {
                    // A committed held guard owns the direction check, just as an
                    // active guard does. Do not fall back to a different stance arc.
                    var passive = held ? contact.HeldPotential : profile;
                    if (passive is not { } covered)
                        return null;

                    covered = AsHeldPassive(covered);
                    return CanInterceptMelee(covered, contact.Blockable) ? covered : null;
                }

                // An already active attempt takes priority over a later grace.
                if (!contact.Blockable || profile == null)
                    continue;

                if (attempt.InputId == 0 && !captured)
                    continue;

                if (attempt.IsActiveAt(impact, confirmationDeadline, inputOrder, MeleeBlockGrace, true))
                    graceAttempt = attempt;
            }

            if (graceAttempt is { } grace)
            {
                var profile = grace.MatchesActivation(contact.CapturedActiveItem, contact.ActiveStart)
                    ? contact.AtImpact : contact.Potential;
                if (profile is { } block)
                {
                    activeStart = grace.Start;
                    return block with { Active = true, Hasty = grace.Hasty, HeldInput = false };
                }
            }
        }

        // On the server, no stale snapshot fallback: both active and stance
        // coverage come from history. The contact only supplies frozen geometry.
        if (_net.IsServer)
            return ResolveStanceAtImpact(defender, contact, impact, confirmationDeadline, inputOrder);

        activeStart = contact.ActiveStart;
        return FilterConfirmedBlock(defender, contact.AtImpact, impact);
    }

    private MedievalBlock? FilterConfirmedBlock(EntityUid defender, MedievalBlock? block, TimeSpan impact) =>
        block is { Active: false } && IsOffBalanceAt(defender, impact) ? null : block;

    public bool WouldConfirmMeleeBlock(EntityUid defender, MedievalBlockContact contact,
        TimeSpan impact, TimeSpan confirmationDeadline, long inputOrder) =>
        ResolveMeleeBlockAtImpact(defender, contact, impact, confirmationDeadline, inputOrder, out _) != null;

    public EntityUid? GetPotentialActiveItem(EntityUid user) => GetPotentialActiveItem(user, out _);

    private EntityUid? GetPotentialActiveItem(EntityUid user, out ActiveBlockSource? weaponSource)
    {
        weaponSource = null;
        return CanGuard(user) ? FindActiveItem(user, out weaponSource) : null;
    }

    private bool CanGuard(EntityUid user)
    {
        if (!_combat.IsInCombatMode(user) || !NpcCanGuard(user))
            return false;

        if (!_mobState.IsAlive(user) || !_actionBlocker.CanInteract(user, null))
            return false;

        return !TryComp<StaminaComponent>(user, out var stamina) || !stamina.Critical;
    }

    private bool CanMaintainStance(EntityUid user)
    {
        if (!CanGuard(user))
            return false;

        if (HasComp<StunnedComponent>(user) || HasComp<KnockedDownComponent>(user))
            return false;

        return !TryComp<PoiseComponent>(user, out var poise) || !poise.HasPoiseBreakPenalties;
    }

    private EntityUid? FindActiveItem(EntityUid user, out ActiveBlockSource? weaponSource)
    {
        weaponSource = null;
        if (TryComp<MedievalBlockStateComponent>(user, out var state) && state.StanceShield is { } stance &&
            HasStanceShield(user, stance))
            return stance;

        var active = _hands.GetActiveItem(user);
        if (active is { } held && IsMedievalShield(held))
            return held;

        foreach (var item in _hands.EnumerateHeld(user))
        {
            if (item != active && IsMedievalShield(item))
                return item;
        }

        EntityUid? best = null;
        var bestPriority = int.MinValue;
        if (active is { } weapon && ResolveActiveBlock(user, weapon) is { } selected)
        {
            best = weapon;
            weaponSource = selected;
            bestPriority = selected.SelectionPriority;
        }

        foreach (var item in _hands.EnumerateHeld(user))
        {
            if (item == active || ResolveActiveBlock(user, item) is not { } candidate || candidate.SelectionPriority <= bestPriority)
                continue;

            best = item;
            weaponSource = candidate;
            bestPriority = candidate.SelectionPriority;
        }

        return best ?? GetNpcIntrinsicBlockWeapon(user);
    }

    private bool IsMedievalShield(EntityUid item) =>
        TryComp<BlockingComponent>(item, out var shield) && shield.MedievalProfile != null;

    private MedievalBlock CreateActiveBlock(EntityUid user, EntityUid item, MedievalBlockProfilePrototype profile, bool hasty = false) =>
        IsNpcIntrinsicShield(user, item) || IsMedievalShield(item)
            ? new MedievalBlock(profile, true, Shield: item, Hasty: hasty)
            : new MedievalBlock(profile, true, Weapon: item, Hasty: hasty);

    internal MedievalBlockProfilePrototype? GetProfile(EntityUid item)
    {
        if (TryComp<BlockingComponent>(item, out var shield) && shield.MedievalProfile is { } shieldProfile)
            return _prototypes.Index(shieldProfile);
        if (TryComp<AdvancedLightAttackComponent>(item, out var weapon))
            return _prototypes.Index(weapon.BlockProfile ?? _prototypes.Index(weapon.Preset).BlockProfile);
        return null;
    }

    public bool SetStance(EntityUid user, EntityUid shield, bool raised, TimeSpan? inputTime = null)
    {
        if (!SimulatesGuard(user))
            return false;
        if (raised && (!CanMaintainStance(user) || !HasStanceShield(user, shield)))
            return false;
        if (raised && UsesGuardPower(user) && IsParryCommitted(user, _timing.CurTime))
            return false;

        var state = EnsureComp<MedievalBlockStateComponent>(user);
        EntityUid? expectedShield = raised ? null : shield;
        if (state.StanceShield != expectedShield)
            return false;

        if (raised)
            _aim.StartGuardAim(user);

        state.StanceShield = raised ? shield : null;
        RecordStanceTransition(user, shield, raised, inputTime ?? _timing.CurTime);
        if (!state.StanceCollisionSuspended && GetStanceProfile(user, shield)?.StanceBlocksMovement == true)
            SetStanceCollision(user, state, raised &&
                (!UsesGuardPower(user) || !IsOffBalanceAt(user, state, _timing.CurTime)));

        Changed(user, state);
        return true;
    }

    private void SetStanceCollision(EntityUid user, MedievalBlockStateComponent state, bool raised)
    {
        if (raised)
        {
            // Same collision groups that the table/railing vault disables on the climber.
            _fixtures.TryCreateFixture(user, new PhysShapeCircle(0.35f), StanceFixture,
                collisionLayer: (int)(CollisionGroup.TableLayer | CollisionGroup.LowImpassable), hard: true);
            if (!HasComp<ClimbableComponent>(user))
            {
                EnsureComp<ClimbableComponent>(user);
                state.AddedClimbable = true;
            }

            return;
        }

        _fixtures.DestroyFixture(user, StanceFixture);
        if (!state.AddedClimbable)
            return;

        RemComp<ClimbableComponent>(user);
        state.AddedClimbable = false;
    }

    public void ReleaseItem(EntityUid user, EntityUid item)
    {
        if (!SimulatesGuard(user) || !TryComp<MedievalBlockStateComponent>(user, out var state))
            return;

        if (state.ActiveItem != item && state.VisualItem != item && state.HeldBlockItem != item)
            return;

        if (state.ActiveItem == item)
            EndBlockWindow(user, state, _timing.CurTime, interrupted: true);
        else if (state.VisualItem == item)
            InterruptBlockAttempt(user, item, state.ActiveFrom, _timing.CurTime);

        if (state.HeldBlockItem == item)
        {
            CloseHeldBlockInput(user, state, _timing.CurTime, _timing.CurTime);
            Changed(user, state);
        }
    }

    public override void Update(float frameTime)
    {
        PruneBlockInputHistory();
        var query = EntityQueryEnumerator<MedievalBlockStateComponent>();
        while (query.MoveNext(out var user, out var state))
        {
            // A remote client's prediction clock is ahead of the snapshot that owns this guard.
            if (!SimulatesGuard(user))
                continue;

            UpdateGuardPower(user, state);

            if (state.StanceShield is { } shield && (!CanMaintainStance(user) || !HasStanceShield(user, shield)))
                LowerStance(user, shield);

            UpdateOffBalance(user, state);

            if (state.BlockInputHeld && (state.HeldBlockItem is not { } heldItem ||
                !CanMaintainActiveGuard(user, heldItem)))
            {
                CloseHeldBlockInput(user, state, _timing.CurTime, _timing.CurTime);
                Changed(user, state);
            }

            if (state.VisualItem is not { } item)
                continue;

            if (state.ActiveItem == null)
            {
                if (state.AwaitingBlockOutcome && !CanMaintainActiveGuard(user, item))
                    InterruptBlockAttempt(user, item, state.ActiveFrom, _timing.CurTime);
                // The Off Balance arc continues to use this block's equipment artwork.
                if (!state.AwaitingBlockOutcome && _timing.CurTime >= state.OffBalanceUntil &&
                    _timing.CurTime >= state.ActiveUntil + _timing.TickPeriod)
                {
                    state.VisualItem = null;
                    Dirty(user, state);
                }

                continue;
            }

            if (_timing.CurTime >= state.ActiveUntil)
                EndBlockWindow(user, state, state.ActiveUntil);
            else if (!CanMaintainActiveGuard(user, item))
                EndBlockWindow(user, state, _timing.CurTime, interrupted: true);
            else if (state.ActivationPending && _timing.CurTime >= state.ActiveFrom)
            {
                state.ActivationPending = false;
                Changed(user, state);
            }
        }
    }

    private bool SimulatesGuard(EntityUid user) => _net.IsServer || _players.LocalEntity == user;

    private void OnCombatModeChanged(EntityUid user, MedievalBlockStateComponent state, ref CombatModeCheck args)
    {
        if (args.NewValue || !SimulatesGuard(user))
            return;

        if (state.ActiveItem != null)
            EndBlockWindow(user, state, _timing.CurTime, interrupted: true);
        else if (state.VisualItem is { } item)
            InterruptBlockAttempt(user, item, state.ActiveFrom, _timing.CurTime);
        CloseHeldBlockInput(user, state, _timing.CurTime, _timing.CurTime);
        state.VisualItem = null;
        if (state.StanceShield is { } shield)
            LowerStance(user, shield);
        Changed(user, state);
    }

    private void LowerStance(EntityUid user, EntityUid shield)
    {
        if (!TryComp<BlockingComponent>(shield, out var component) || !_blocking.StopBlocking(shield, component, user))
            SetStance(user, shield, false);
    }

    private void Changed(EntityUid user, MedievalBlockStateComponent state)
    {
        UpdateGuardPower(user, state);
        Dirty(user, state);
        _movement.RefreshMovementSpeedModifiers(user);
    }

    private void OnState(EntityUid user, MedievalBlockStateComponent state, ref AfterAutoHandleStateEvent args)
    {
        if (_earlyBlockCues.TryGetValue(user, out var cue) && state.ActiveFrom >= cue.Activation.Start)
            _earlyBlockCues.Remove(user);
        _movement.RefreshMovementSpeedModifiers(user);
    }

    private void OnRefreshSpeed(EntityUid user, MedievalBlockStateComponent state, RefreshMovementSpeedModifiersEvent args)
    {
        if (GetMovementMultiplier(user, state, _timing.CurTime) is not { } multiplier)
            return;

        var speed = Math.Clamp(multiplier, 0f, 1f);
        args.ModifySpeed(speed, speed);
    }

    public bool HasStance(EntityUid user) =>
        TryComp<MedievalBlockStateComponent>(user, out var state) &&
        (UsesGuardPower(user) ? ShieldStanceEnabled(user, state) : GetValidStanceShield(user, state) != null);

    public MedievalBlock? GetGuard(EntityUid user, TimeSpan now) =>
        TryComp<MedievalBlockStateComponent>(user, out var state) ? Guard(user, state, now) : null;

    public MedievalVisualGuard? GetVisualGuard(EntityUid user, TimeSpan now)
    {
        if (!_combat.IsInCombatMode(user))
            return null;

        TryComp<MedievalBlockStateComponent>(user, out var state);
        if (GetKnownBlockActivation(user, state) is { } visual &&
            ResolveActiveBlock(user, visual.Item) is { } active)
        {
            var visible = visual.IsVisibleAt(now);
            if (!visible && (visual.Hasty || !SimulatesGuard(user)) && visual.CoversMeleeImpact(now, MeleeBlockGrace))
                visible = GetPotentialActiveItem(user) == visual.Item;

            if (visible)
                return new MedievalVisualGuard(GetGuardDisplayWidth(user, active.ArcDegrees), Activation: visual);
        }

        // Use the same passive guard eligibility and priority as actual hits.
        // The observer clock may lag behind the owner's simulation clock.
        var guardPower = UsesGuardPower(user);
        if (guardPower && state != null && HeldPassiveGuard(user, state, now) is { } held)
            return new MedievalVisualGuard(GetGuardDisplayWidth(user, held.Profile.ArcDegrees),
                HeldItem: held.Shield ?? held.Weapon);

        if (GetValidStanceShield(user, state, guardPower ? now : _timing.CurTime) is not { } shield ||
            GetVisualStanceArc(user, shield) is not { } arc)
            return null;

        return new MedievalVisualGuard(GetGuardDisplayWidth(user, arc), StanceShield: shield);
    }

    private MedievalBlockActivation? GetKnownBlockActivation(EntityUid user, MedievalBlockStateComponent? state)
    {
        if (_earlyBlockCues.TryGetValue(user, out var cue) && GetPotentialActiveItem(user) == cue.Activation.Item)
            return cue.Activation;

        return state?.VisualItem is { } item ? new MedievalBlockActivation(item, state.ActiveFrom, state.ActiveUntil, state.Hasty) : null;
    }

    private MedievalBlock? Guard(EntityUid user, MedievalBlockStateComponent state) => Guard(user, state, _timing.CurTime);

    private MedievalBlock? Guard(EntityUid user, MedievalBlockStateComponent state, TimeSpan now)
    {
        if (!_combat.IsInCombatMode(user))
            return null;

        if (state.ActiveItem is { } item && state.ActiveFrom <= now && now < state.ActiveUntil)
        {
            if (CanMaintainActiveGuard(user, item) && ResolveActiveBlock(user, item) is { } active)
                return CreateActiveBlock(user, item, active.CreateProfile(), state.Hasty);
        }

        if (UsesGuardPower(user) && HeldPassiveGuard(user, state, now) is { } held)
            return held;

        return Stance(user, state);
    }

    private MedievalBlock? HeldPassiveGuard(EntityUid user, MedievalBlockStateComponent state, TimeSpan now)
    {
        if (!state.BlockInputHeld || now < state.HeldPassiveFrom || IsOffBalanceAt(user, state, now))
            return null;
        if (state.HeldBlockItem is not { } item || !CanMaintainActiveGuard(user, item))
            return null;
        if (ResolveActiveBlock(user, item) is not { } source)
            return null;

        return AsHeldPassive(CreateActiveBlock(user, item, source.CreateProfile()));
    }

    private static MedievalBlock AsHeldPassive(MedievalBlock block) =>
        block with { Active = false, Hasty = false, HeldInput = true };

    private static bool CanInterceptMelee(MedievalBlock block, bool blockable) =>
        blockable || (!block.Active && block.Shield != null);

    private bool ShieldStanceEnabled(EntityUid user, MedievalBlockStateComponent state) =>
        state.StanceShield is { } shield && CanMaintainStance(user) && HasStanceShield(user, shield);

    private MedievalBlock? Stance(EntityUid user, MedievalBlockStateComponent state) =>
        GetValidStanceShield(user, state) is { } shield && GetStanceProfile(user, shield) is { } stance
            ? new MedievalBlock(stance, false, shield)
            : null;

    private EntityUid? GetValidStanceShield(EntityUid user, MedievalBlockStateComponent? state) =>
        GetValidStanceShield(user, state, _timing.CurTime);

    private EntityUid? GetValidStanceShield(EntityUid user, MedievalBlockStateComponent? state, TimeSpan now)
    {
        if (state == null || IsOffBalanceAt(user, state, now))
            return null;

        return ShieldStanceEnabled(user, state) ? state.StanceShield : null;
    }

    public bool HasPassiveRayStop(EntityUid user)
    {
        foreach (var item in _hands.EnumerateHeld(user))
        {
            if (TryComp<BlockingComponent>(item, out var shield) && shield.StopsMeleeRayWhileHeld)
                return true;
        }

        var slots = _inventory.GetSlotEnumerator(user);
        while (slots.NextItem(out var item))
        {
            if (TryComp<BlockingComponent>(item, out var shield) && shield.StopsMeleeRayWhileEquipped)
                return true;
        }

        return false;
    }

    public MedievalBlock? GetBlockAgainst(EntityUid user, EntityUid? source)
    {
        // A returning shot can still be attributed to the defender who fired it.
        if (ReflectedGuardOrigin(user, source) != null &&
            _confirmedProfiles?.TryGetValue(user, out var reflected) == true)
            return reflected;

        if (source == null || source == user)
            return null;
        if (_confirmedAttacker == source && _confirmedProfiles?.TryGetValue(user, out var confirmed) == true)
            return confirmed;
        return GetLiveBlockAgainst(user, source.Value);
    }

    private MapCoordinates? ReflectedGuardOrigin(EntityUid target, EntityUid? source) =>
        _reflectedGuardHit is { } hit && hit.Target == target && hit.Shooter == source ? hit.Origin : null;

    private MedievalBlock? GetLiveBlockAgainst(EntityUid user, EntityUid source)
    {
        if (!TryComp(source, out TransformComponent? xform))
            return null;
        return GetBlockAgainst(user, _transform.GetMapCoordinates(source, xform: xform));
    }

    public MedievalBlock? GetBlockAgainst(EntityUid user, MapCoordinates source, bool blockable = true, Vector2? collisionPosition = null)
    {
        if (!TryComp<MedievalBlockStateComponent>(user, out var state) ||
            Guard(user, state) is not { } block || !TryComp(user, out TransformComponent? xform))
        {
            return null;
        }

        if (!CanInterceptMelee(block, blockable) || !Covers(user, block.Profile, IncomingAngle(xform, source, collisionPosition)))
            return null;

        return PrepareGuardForHit(user, block);
    }

    public MedievalBlockContact CaptureMeleeContact(EntityUid user, EntityUid source, bool blockable = true) =>
        source != user && TryComp(source, out TransformComponent? xform)
            ? CaptureMeleeContact(user, _transform.GetMapCoordinates(source, xform: xform), blockable) : default;

    public MedievalBlockContact CaptureMeleeContact(EntityUid user, MapCoordinates source, bool blockable = true, Vector2? collisionPosition = null, IReadOnlyList<Vector2>? rayContacts = null)
    {
        if (!TryComp(user, out TransformComponent? xform))
            return default;

        var (position, rotation) = _transform.GetWorldPositionRotation(xform);
        var center = collisionPosition ?? position;
        var heading = _aim.GetGuardHeading(xform, rotation);
        var sourceDelta = source.Position - center;
        var distance = sourceDelta.Length();
        var sameMap = source.MapId == xform.MapID;
        double? angle = sameMap && sourceDelta.LengthSquared() >= 0.000001f
            ? Math.Abs(Angle.ShortestDistance(heading, sourceDelta.ToWorldAngle()).Degrees)
            : null;
        double? contactAngle = null;
        if (angle != null && distance < CloseBlockAssistRadius && rayContacts != null)
        {
            // The smallest absolute contact angle represents "any ray in the arc" for
            // every guard profile, without re-reading guard state for each sample.
            foreach (var point in rayContacts)
            {
                var delta = point - center;
                if (delta.LengthSquared() < 0.000001f)
                    continue;
                var sample = Math.Abs(Angle.ShortestDistance(heading, delta.ToWorldAngle()).Degrees);
                if (double.IsFinite(sample) && (contactAngle == null || sample < contactAngle.Value))
                    contactAngle = sample;
            }
        }

        bool CoversRay(MedievalBlockProfilePrototype profile) =>
            CoversMeleeRay(GetGuardArc(user, profile), angle, distance, contactAngle);

        MedievalBlock? atImpact = null;
        TimeSpan? activeStart = null;
        EntityUid? capturedActiveItem = null;
        EntityUid? capturedHeldItem = null;
        MedievalBlock? heldPotential = null;
        var allowPassive = UsesGuardPower(user);
        List<MedievalBlock>? stanceCandidates = null;
        if (_net.IsServer && CanMaintainStance(user))
        {
            foreach (var shield in _hands.EnumerateHeld(user))
            {
                if (IsMedievalShield(shield))
                    CaptureStance(shield);
            }
            if (IsNpcIntrinsicShield(user, user))
                CaptureStance(user);
        }

        void CaptureStance(EntityUid shield)
        {
            if (GetStanceProfile(user, shield) is { } stanceProfile && CoversRay(stanceProfile))
                (stanceCandidates ??= new()).Add(new MedievalBlock(stanceProfile, false, Shield: shield));
        }

        if (TryComp<MedievalBlockStateComponent>(user, out var state) &&
            Guard(user, state) is { } guard)
        {
            // An active commitment supersedes the stance even when it fails to catch the hit.
            if (guard.Active)
            {
                activeStart = state.ActiveFrom;
                capturedActiveItem = guard.Shield ?? guard.Weapon;
            }
            if (guard.HeldInput)
            {
                capturedHeldItem = guard.Shield ?? guard.Weapon;
                if (CoversRay(guard.Profile))
                    heldPotential = guard;
            }
            if (CanInterceptMelee(guard, blockable) && CoversRay(guard.Profile))
                atImpact = guard;
        }

        if (GetPotentialActiveItem(user, out var weaponSource) is not { } item ||
            (weaponSource ?? ResolveActiveBlock(user, item))?.CreateProfile() is not { } profile ||
            !(profile.Window > 0f) || GetGuardArc(user, profile) == 0)
        {
            return new(null, null, atImpact, activeStart, false, blockable, capturedActiveItem, stanceCandidates,
                capturedHeldItem, heldPotential, allowPassive);
        }

        var active = CreateActiveBlock(user, item, profile);
        var contact = new MedievalBlockContact(item, active, atImpact, activeStart, CoversRay(profile), blockable,
            capturedActiveItem, stanceCandidates, capturedHeldItem, heldPotential, allowPassive);
        var impact = _timing.CurTime;
        if (activeStart != null || GetKnownBlockActivation(user, state) is not { } known)
            return contact;

        if (!CanCaptureEarlyActivation(user, state, known, impact))
            return contact;

        if (!AcceptsMeleeActivation(contact, known, impact) || contact.Resolve(known) is not { Active: true } block)
            return contact;

        return contact with { AtImpact = block, ActiveStart = known.Start, CapturedActiveItem = known.Item };
    }

    private bool CanCaptureEarlyActivation(EntityUid user, MedievalBlockStateComponent? state,
        MedievalBlockActivation activation, TimeSpan impact)
    {
        if (_net.IsClient)
            return true;

        if (!activation.Hasty || state?.ActiveItem != activation.Item)
            return false;

        return impact < activation.Start && IsActiveItemValid(user, activation.Item);
    }

    public bool AcceptsMeleeActivation(MedievalBlockContact contact, MedievalBlockActivation activation, TimeSpan impact) =>
        contact.AcceptsActivation(activation, impact, MeleeBlockGrace);

    private double? IncomingAngle(TransformComponent xform, MapCoordinates source, Vector2? collisionPosition)
    {
        var (position, rotation) = _transform.GetWorldPositionRotation(xform);
        // The contact position belongs to the collision query. Guard heading is
        // sampled from the defender at impact and retained during confirmation.
        var delta = source.Position - (collisionPosition ?? position);
        if (source.MapId != xform.MapID || delta.LengthSquared() < 0.000001f)
            return null;

        return Math.Abs(Angle.ShortestDistance(_aim.GetGuardHeading(xform, rotation),
            delta.ToWorldAngle()).Degrees);
    }

    private bool Covers(EntityUid user, MedievalBlockProfilePrototype profile, double? angle)
    {
        var halfWidth = GetGuardArc(user, profile) * 0.5;
        return halfWidth > 0 && angle <= halfWidth + 0.00001;
    }

    // Impact distances are center-to-center in tiles.
    public const float CloseBlockAssistRadius = 1f;
    public const float FullBlockAssistRadius = 0.7f;
    private const double MaxExtraBlockHalfAngle = 15.0;

    public static double AssistedBlockHalfAngle(int widthDegrees, float distance)
    {
        var half = widthDegrees * 0.5;
        if (half <= 0 || half >= 90 || !float.IsFinite(distance))
            return half;

        var strength = Math.Clamp((CloseBlockAssistRadius - distance) /
            (CloseBlockAssistRadius - FullBlockAssistRadius), 0f, 1f);
        return Math.Min(90.0, half + MaxExtraBlockHalfAngle * strength);
    }

    public static bool CoversMeleeRay(int widthDegrees, double? sourceAngle, float distance, double? contactAngle)
    {
        const double epsilon = 0.00001;
        var half = widthDegrees * 0.5;
        if (half <= 0 || sourceAngle is not { } incoming || !double.IsFinite(incoming))
            return false;
        if (incoming <= half + epsilon)
            return true;

        // Keep the original arc for the actual ray contact. The assistance only
        // admits close attackers slightly outside it, never flank/rear attackers.
        if (!float.IsFinite(distance) || distance >= CloseBlockAssistRadius)
            return false;

        if (incoming > AssistedBlockHalfAngle(widthDegrees, distance) + epsilon)
            return false;

        return contactAngle is { } contact && double.IsFinite(contact) && contact <= half + epsilon;
    }

    public IDisposable BeginConfirmedHit(EntityUid attacker,
        IReadOnlyDictionary<EntityUid, MedievalBlock?> profiles,
        IReadOnlyDictionary<EntityUid, Angle>? impactHeadings = null,
        TimeSpan? impactTime = null, EntityUid? attackWeapon = null, uint attackId = 0, bool direct = false)
    {
        var scope = new ConfirmedHitScope(this, _confirmedAttacker, _confirmedProfiles, _confirmedImpactHeadings,
            _confirmedImpactTime, _confirmedAttackWeapon, _confirmedAttackId, _directGuardHit, _reflectedGuardHit);
        _directGuardHit = direct;
        _reflectedGuardHit = null;
        _confirmedAttacker = attacker;
        _confirmedAttackWeapon = attackWeapon;
        _confirmedAttackId = attackId;
        _confirmedImpactTime = impactTime;
        _confirmedProfiles = profiles;
        _confirmedImpactHeadings = impactHeadings;
        return scope;
    }

    /// <summary>Freeze a direct hit's guard through health, stamina and poise without
    /// using melee presentation, linger or a confirmation delay.</summary>
    public IDisposable? BeginDirectGuardHit(EntityUid target, EntityUid? source)
    {
        if (!UsesGuardPower(target) || source is not { } attacker || attacker == target)
            return null;

        return FreezeDirectGuardHit(target, attacker, GetLiveBlockAgainst(target, attacker));
    }

    /// <summary>Share the terminal segment's guard between damage attributed to the shooter and poise attributed to the reflector.</summary>
    public IDisposable? BeginReflectedGuardHit(EntityUid target, EntityUid? shooter, EntityUid reflector, MapCoordinates origin)
    {
        if (!UsesGuardPower(target))
            return null;

        var scope = FreezeDirectGuardHit(target, reflector, GetBlockAgainst(target, origin));
        _reflectedGuardHit = (target, shooter, origin);
        return scope;
    }

    // Deferred contact/throw poise retains its contact geometry but must still
    // respect guard power already spent by an earlier resolved hit.
    public IDisposable? BeginDirectGuardHit(EntityUid target, EntityUid? source, MedievalBlock? captured)
    {
        if (!UsesGuardPower(target) || source is not { } attacker || attacker == target)
            return null;

        return FreezeDirectGuardHit(target, attacker, PrepareGuardForHit(target, captured));
    }

    private IDisposable FreezeDirectGuardHit(EntityUid target, EntityUid attacker, MedievalBlock? block) =>
        BeginConfirmedHit(attacker, new Dictionary<EntityUid, MedievalBlock?> { [target] = block }, direct: true);

    private sealed class ConfirmedHitScope(MedievalBlockingSystem owner, EntityUid? previousAttacker,
        IReadOnlyDictionary<EntityUid, MedievalBlock?>? previousProfiles,
        IReadOnlyDictionary<EntityUid, Angle>? previousImpactHeadings, TimeSpan? previousImpactTime,
        EntityUid? previousAttackWeapon, uint previousAttackId, bool previousDirect,
        (EntityUid Target, EntityUid? Shooter, MapCoordinates Origin)? previousReflected) : IDisposable
    {
        public void Dispose()
        {
            owner._directGuardHit = previousDirect;
            owner._reflectedGuardHit = previousReflected;
            owner._confirmedAttacker = previousAttacker;
            owner._confirmedAttackWeapon = previousAttackWeapon;
            owner._confirmedAttackId = previousAttackId;
            owner._confirmedImpactTime = previousImpactTime;
            owner._confirmedProfiles = previousProfiles;
            owner._confirmedImpactHeadings = previousImpactHeadings;
        }
    }

    public void LingerAfterActiveHit(EntityUid user, MedievalBlock block, TimeSpan started, TimeSpan impact,
        MedievalBlockStateComponent? state = null)
    {
        if (!_net.IsServer || !block.Active || UsesGuardPower(user))
            return;

        if ((block.Shield ?? block.Weapon) is not { } item || !_blockInputHistory.TryGetValue(user, out var attempts))
            return;

        for (var i = attempts.Count - 1; i >= 0; i--)
        {
            var attempt = attempts[i];
            if (!attempt.MatchesActivation(item, started))
                continue;

            var updated = attempt.LingerAfterHit(impact, ActiveBlockLinger);
            attempts[i] = updated;
            if (!Resolve(user, ref state, false) || state.ActiveFrom != started)
                return;

            if (state.VisualItem is { } visualItem && visualItem != item)
                return;

            if (state.ActiveItem is { } activeItem && activeItem != item)
                return;

            var firstInterception = !state.InterceptedAttack;
            state.InterceptedAttack = true;
            var endChanged = updated.EffectiveEnd != attempt.EffectiveEnd;
            if (endChanged)
            {
                var delta = updated.EffectiveEnd - state.ActiveUntil;
                state.ActiveUntil = updated.EffectiveEnd;
                state.NextActiveBlockTime += delta;
                // A delayed confirmation can legitimately extend the interval
                // beyond the current clock. Never reopen an interrupted guard.
                if (CanReopenAfterLinger(user, state, updated, item))
                {
                    state.ActiveItem = item;
                    state.VisualItem = item;
                    state.ActivationPending = _timing.CurTime < state.ActiveFrom;
                    state.AwaitingBlockOutcome = false;
                }
            }

            if (state.ActiveItem != null && _timing.CurTime >= state.ActiveUntil)
                EndBlockWindow(user, state, state.ActiveUntil);
            else if (firstInterception || endChanged)
                Changed(user, state);
            return;
        }
    }

    private bool CanReopenAfterLinger(EntityUid user, MedievalBlockStateComponent state,
        MedievalBlockInputAttempt attempt, EntityUid item)
    {
        if (state.ActiveItem != null || attempt.InterruptedAt != null)
            return false;

        if (_timing.CurTime >= attempt.EffectiveEnd)
            return false;

        return CanGuard(user) && IsActiveItemValid(user, item);
    }

    private void LingerAfterDirectHit(EntityUid user, MedievalBlockStateComponent state, MedievalBlock block, EntityUid? source)
    {
        // The deferred melee path already handled this hit with its original activation timestamp.
        if (!IsConfirmedMeleeTarget(user, source))
            LingerAfterActiveHit(user, block, state.ActiveFrom, _timing.CurTime, state);
    }

    private SoundSpecifier GetWeaponBlockImpactSound(EntityUid weapon)
    {
        // Read the parry effect's sound without spawning its visual effect.
        if (!TryComp<MeleeParryComponent>(weapon, out var parry))
            return DefaultWeaponBlockImpactSound;

        if (!_prototypes.TryIndex(new EntProtoId(parry.ParryEffectSuccess), out var effect))
            return DefaultWeaponBlockImpactSound;

        if (!effect.TryGetComponent<EmitSoundOnSpawnComponent>(out var emitter, EntityManager.ComponentFactory))
            return DefaultWeaponBlockImpactSound;

        return emitter.Sound is { } sound ? sound : DefaultWeaponBlockImpactSound;
    }

    // Use the frozen melee result, not a new guard check after the confirmation delay.
    // This is called once per resolved defender, even when no health damage is applied.
    private void OnMeleeImpactSound(ref MeleeImpactSoundEvent args)
    {
        var user = args.Target;
        if (_directGuardHit || _confirmedAttacker != args.Attacker ||
            _confirmedProfiles?.TryGetValue(user, out var confirmed) != true ||
            confirmed is not { } block)
            return;

        args.SuppressNormalImpact = true;
        if (_net.IsServer)
        {
            if (_confirmedImpactHeadings?.TryGetValue(user, out var heading) == true)
                PublishBlockImpact(user, block, heading, confirmedMelee: true);

            if (block.Shield is { } shield)
            {
                // The shield may have been destroyed or removed during confirmation.
                var sound = TryComp<BlockingComponent>(shield, out var blocking)
                    ? blocking.BlockSound
                    : new SoundPathSpecifier("/Audio/Weapons/block_metal1.ogg");
                _audio.PlayPvs(sound, user);
            }
            else if (block.Weapon is { } weapon)
            {
                _audio.PlayPvs(GetWeaponBlockImpactSound(weapon), user);
            }
        }
    }

    private void PublishBlockImpact(EntityUid user, MedievalBlock block, Angle heading, bool confirmedMelee = false)
    {
        if ((block.Shield ?? block.Weapon) is not { } item || TerminatingOrDeleted(user))
            return;

        // The stock sprite can still play if the defending item has since been destroyed.
        var netItem = TerminatingOrDeleted(item) ? (NetEntity?)null : GetNetEntity(item);
        RaiseNetworkEvent(new MeleeBlockImpactCueEvent(GetNetEntity(user), netItem,
            heading, block.Active, confirmedMelee ? _confirmedImpactTime ?? _timing.CurTime : _timing.CurTime,
            confirmedMelee && _confirmedAttacker is { } attacker && !TerminatingOrDeleted(attacker) ? GetNetEntity(attacker) : null,
            confirmedMelee && _confirmedAttackWeapon is { } attackWeapon && !TerminatingOrDeleted(attackWeapon) ? GetNetEntity(attackWeapon) : null,
            confirmedMelee ? _confirmedAttackId : 0), Filter.Pvs(user, entityManager: EntityManager));
    }

    private bool IsConfirmedMeleeTarget(EntityUid user, EntityUid? source) =>
        !_directGuardHit && _confirmedAttacker == source && _confirmedProfiles?.ContainsKey(user) == true;

    private void OnDamage(EntityUid user, MedievalBlockStateComponent state, DamageModifyEvent args)
    {
        if (GetBlockAgainst(user, args.Origin) is not { } profile)
            return;

        var damage = new DamageSpecifier(args.Damage);
        foreach (var (type, value) in args.Damage.DamageDict)
        {
            if (value <= FixedPoint2.Zero)
                continue;
            var coefficient = type switch
            {
                "Blunt" or "Slash" or "Piercing" => profile.BruteCoefficient,
                "Heat" or "Cold" or "Shock" or "Caustic" or "Radiation" => profile.ElementalCoefficient,
                _ => 1f,
            };
            if (coefficient < 1f)
                damage.DamageDict[type] = value * coefficient;
        }

        if (damage.GetTotal() < args.Damage.GetTotal())
        {
            LingerAfterDirectHit(user, state, profile, args.Origin);
            // Melee impact audio is selected by the hit resolver. Keep the old
            // damage-driven audio for direct/non-melee hits outside that scope.
            var playDirectImpact = _net.IsServer && !IsConfirmedMeleeTarget(user, args.Origin);
            if (playDirectImpact && GetDirectImpactOrigin(user, args.Origin) is { } sourcePosition &&
                TryComp<TransformComponent>(user, out var defenderTransform))
            {
                var defenderPosition = _transform.GetMapCoordinates(user, xform: defenderTransform);
                var delta = sourcePosition.Position - defenderPosition.Position;
                if (sourcePosition.MapId == defenderPosition.MapId && delta.LengthSquared() >= 0.000001f)
                    PublishBlockImpact(user, profile, delta.ToWorldAngle());
            }

            if (profile.Shield is { } shield && !TerminatingOrDeleted(shield))
            {
                if (playDirectImpact && TryComp<BlockingComponent>(shield, out var blocking))
                    _audio.PlayPvs(blocking.BlockSound, user);

                if (shield != user)
                    _damageable.TryChangeDamage(shield, args.Damage - damage);
            }
            else if (playDirectImpact && profile is { Active: true, Weapon: { } weapon })
            {
                _audio.PlayPvs(GetWeaponBlockImpactSound(weapon), user);
            }
        }

        args.Damage = damage;
    }

    private MapCoordinates? GetDirectImpactOrigin(EntityUid target, EntityUid? source)
    {
        if (ReflectedGuardOrigin(target, source) is { } reflected)
            return reflected;

        return source is { } attacker && TryComp<TransformComponent>(attacker, out var xform)
            ? _transform.GetMapCoordinates(attacker, xform: xform)
            : null;
    }

    private void OnStamina(EntityUid user, MedievalBlockStateComponent state, ref BeforeStaminaDamageEvent args)
    {
        if (args.Value > 0f && GetBlockAgainst(user, args.Origin) is { } profile)
        {
            var coefficient = profile.PoiseAndStaminaCoefficient;
            args.Value *= coefficient;
            if (coefficient < 1f)
                LingerAfterDirectHit(user, state, profile, args.Origin);
        }
    }
}

[Serializable, NetSerializable]
public sealed class MedievalBlockPressedEvent : EntityEventArgs
{
    public NetEntity Item;
    public uint InputId;
    public GameTick InputTick;
}

[Serializable, NetSerializable]
public sealed class MedievalBlockReleasedEvent : EntityEventArgs
{
    /// <summary>Monotonic sequence ID for this release transition.</summary>
    public uint InputId;
    /// <summary>The press transition whose held interval is being closed.</summary>
    public uint PressInputId;
    public GameTick InputTick;
}

public readonly record struct MedievalBlockActivation(EntityUid Item, TimeSpan Start, TimeSpan End, bool Hasty = false)
{
    public bool IsVisibleAt(TimeSpan now) => Start <= now && now < End;

    public bool CoversMeleeImpact(TimeSpan impact, TimeSpan grace) =>
        End > Start && Start - grace <= impact && impact < End;
}

public readonly record struct MedievalVisualGuard(int Width,
    EntityUid? StanceShield = null, MedievalBlockActivation? Activation = null, EntityUid? HeldItem = null);

/// <summary>Guard eligibility and directional coverage frozen at melee contact.</summary>
public readonly record struct MedievalBlockContact(EntityUid? Item, MedievalBlock? Potential,
    MedievalBlock? AtImpact, TimeSpan? ActiveStart, bool Covers, bool Blockable = true,
    EntityUid? CapturedActiveItem = null, IReadOnlyList<MedievalBlock>? StanceCandidates = null,
    EntityUid? CapturedHeldItem = null, MedievalBlock? HeldPotential = null, bool AllowsPassive = false)
{
    public bool CanChange => AtImpact != null || StanceCandidates is { Count: > 0 } ||
        (Item != null && Covers && (Blockable || (AllowsPassive && Potential?.Shield != null)));

    internal bool AcceptsActivation(MedievalBlockActivation attempt, TimeSpan impact, TimeSpan grace)
    {
        if (!CanChange || Item != attempt.Item || !attempt.CoversMeleeImpact(impact, grace))
            return false;

        // A later press can catch this hit only if the active block covers the original contact.
        return attempt.Start < impact || (ActiveStart == null && Blockable && Covers);
    }

    public MedievalBlock? Resolve(MedievalBlockActivation? activation)
    {
        if (activation == null || ActiveStart != null)
            return AtImpact;

        return Blockable && Covers && Potential is { } block ? block with { Hasty = activation.Value.Hasty } : null;
    }
}
