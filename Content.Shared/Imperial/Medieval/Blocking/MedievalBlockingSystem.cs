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
    private TimeSpan? _confirmedImpactTime;
    private IReadOnlyDictionary<EntityUid, MedievalBlock?>? _confirmedProfiles;
    private IReadOnlyDictionary<EntityUid, Angle>? _confirmedImpactHeadings;
    private readonly Dictionary<EntityUid, (MedievalBlockActivation Activation, TimeSpan PublishedAt)> _earlyBlockCues = new();
    private readonly List<EntityUid> _expiredBlockCues = new();

    public TimeSpan MeleeBlockGrace =>
        AdvancedAttackSystem.TickDuration(MeleeBlockGraceSeconds, _timing.TickRate, _timing.TickPeriod);

    public event Action<EntityUid, MedievalBlockPressedEvent, MedievalBlockActivation?>? BlockInputExecuted;

    public override void Initialize()
    {
        SubscribeAllEvent<MedievalBlockPressedEvent>(OnBlockPressed);
        SubscribeLocalEvent<MedievalBlockStateComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
        SubscribeLocalEvent<MedievalBlockStateComponent, AfterAutoHandleStateEvent>(OnState);
        SubscribeLocalEvent<MedievalBlockStateComponent, CombatModeCheck>(OnCombatModeChanged);
        SubscribeLocalEvent<MedievalBlockStateComponent, DamageModifyEvent>(OnDamage);
        SubscribeLocalEvent<MedievalBlockStateComponent, BeforeStaminaDamageEvent>(OnStamina);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        SubscribeLocalEvent<MeleeImpactSoundEvent>(OnMeleeImpactSound);
        _cueNetwork.BlockCueReceived += OnBlockCue;
        Subs.CVar(_cfg, CCVars.BlockDesyncTolerance, value =>
            _desyncTolerance = MeleeDefenseInputSystem.ClampTolerance(value), true);
        CommandBinds.Builder
            .Bind(ContentKeyFunctions.MedievalBlock, InputCmdHandler.FromDelegate(PressBlock))
            .Register<MedievalBlockingSystem>();
    }

    public override void Shutdown()
    {
        _cueNetwork.BlockCueReceived -= OnBlockCue;
        _earlyBlockCues.Clear();
        CommandBinds.Unregister<MedievalBlockingSystem>();
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args) => _earlyBlockCues.Clear();

    private void PressBlock(ICommonSession? session)
    {
        if (!_net.IsClient || session?.AttachedEntity is not { } user)
            return;

        if (GetPotentialActiveItem(user) is not { } item)
            return;

        TryComp<MedievalBlockStateComponent>(user, out var state);
        var cooldown = _defenseInput.CheckCooldown(_timing.CurTime, state?.NextActiveBlockTime ?? TimeSpan.Zero,
            _desyncTolerance);
        if (cooldown.IsOnCooldown)
            return;

        EntityManager.RaisePredictiveEvent(new MedievalBlockPressedEvent
        {
            Item = GetNetEntity(item),
            InputId = MeleeDefenseInputSystem.NextInputId(state?.LastBlockInputId ?? 0),
            InputTick = _timing.CurTick,
        });
    }

    private void OnBlockPressed(MedievalBlockPressedEvent args, EntitySessionEventArgs session)
    {
        if (session.SenderSession.AttachedEntity is not { } user)
            return;

        if (!TryGetEntity(args.Item, out var item))
            return;

        TryComp<MedievalBlockStateComponent>(user, out var state);
        if (!MeleeDefenseInputSystem.IsNewInput(args.InputId, state?.LastBlockInputId ?? 0))
            return;

        if (!_defenseInput.TryGetPressTime(user, session.SenderSession, args.InputTick, out var pressTime))
            return;

        if (!TryStartPlayerBlock(user, item.Value, pressTime, out var activation))
            return;

        state = Comp<MedievalBlockStateComponent>(user);
        state.LastBlockInputId = args.InputId;
        Dirty(user, state);
        if (activation != null && (_net.IsServer || _timing.IsFirstTimePredicted))
            BlockInputExecuted?.Invoke(user, args, activation);
    }

    public bool TryStartPlayerBlock(EntityUid user, EntityUid item, TimeSpan pressTime, out MedievalBlockActivation? activation)
    {
        activation = null;
        if (!SimulatesGuard(user) || GetPotentialActiveItem(user, out var weaponSource) != item)
            return false;

        var profile = (weaponSource ?? ResolveActiveBlock(user, item))?.CreateProfile();
        if (profile == null && !CanToggleIntrinsicStance(user, item))
            return false;

        TryComp<MedievalBlockStateComponent>(user, out var state);
        var cooldown = _defenseInput.CheckCooldown(pressTime, state?.NextActiveBlockTime ?? TimeSpan.Zero,
            _desyncTolerance);
        if (cooldown.IsOnCooldown)
            return false;

        state ??= EnsureComp<MedievalBlockStateComponent>(user);
        if (profile == null)
            return SetStance(user, item, state.StanceShield != item);

        if (!CanStartActiveBlock(user, state, pressTime))
            return false;

        var hasty = _advancedAttack.HasPendingMeleeAttack(user);
        var window = RegularBlockWindow;
        var starts = pressTime;
        if (hasty)
        {
            window *= ReadBlockMultiplier(CCVars.HastyBlockDurationMultiplier);
            starts += AdvancedAttackSystem.TickDuration(AdvancedAttackSystem.InputDelay, _timing.TickRate, _timing.TickPeriod);
        }

        if (window <= TimeSpan.Zero)
            return false;

        activation = BeginActiveBlock(user, item, state, profile, starts, window, ReadBlockTime(CCVars.BlockReuseInterval), hasty);
        if (hasty)
            _advancedAttack.CancelPendingMeleeAttacks(user);
        return true;
    }

    private MedievalBlockActivation BeginActiveBlock(EntityUid user, EntityUid item, MedievalBlockStateComponent state,
        MedievalBlockProfilePrototype profile, TimeSpan starts, TimeSpan window, TimeSpan reuse, bool hasty = false)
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
        state.LingeringAfterHit = false;
        Changed(user, state);

        var activation = new MedievalBlockActivation(item, state.ActiveFrom, state.ActiveUntil, state.Hasty);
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
        if (!TryGetEntity(message.Defender, out var user) || SimulatesGuard(user.Value) ||
            !TryGetEntity(message.Item, out var item) || message.End <= message.Start)
            return;

        if (TryComp<MedievalBlockStateComponent>(user, out var state) && message.Start <= state.ActiveFrom ||
            _earlyBlockCues.TryGetValue(user.Value, out var current) && message.PublishedAt <= current.PublishedAt)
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

    public EntityUid? GetPotentialActiveItem(EntityUid user) => GetPotentialActiveItem(user, out _);

    private EntityUid? GetPotentialActiveItem(EntityUid user, out ActiveBlockSource? weaponSource)
    {
        weaponSource = null;
        return CanGuard(user) ? FindActiveItem(user, out weaponSource) : null;
    }

    private bool CanGuard(EntityUid user) =>
        _combat.IsInCombatMode(user) && NpcCanGuard(user) && _mobState.IsAlive(user) && _actionBlocker.CanInteract(user, null) &&
        (!TryComp<StaminaComponent>(user, out var stamina) || !stamina.Critical);

    private bool CanMaintainStance(EntityUid user) =>
        CanGuard(user) && !HasComp<StunnedComponent>(user) && !HasComp<KnockedDownComponent>(user) &&
        (!TryComp<PoiseComponent>(user, out var poise) || !poise.HasPoiseBreakPenalties);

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

    public bool SetStance(EntityUid user, EntityUid shield, bool raised)
    {
        if (!SimulatesGuard(user))
            return false;
        if (raised && (!CanMaintainStance(user) || !HasStanceShield(user, shield)))
            return false;

        var state = EnsureComp<MedievalBlockStateComponent>(user);
        EntityUid? expectedShield = raised ? null : shield;
        if (state.StanceShield != expectedShield)
            return false;

        if (raised)
            _aim.StartGuardAim(user);

        state.StanceShield = raised ? shield : null;
        if (!state.StanceCollisionSuspended && GetStanceProfile(user, shield)?.StanceBlocksMovement == true)
            SetStanceCollision(user, state, raised);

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
        if (!SimulatesGuard(user) || !TryComp<MedievalBlockStateComponent>(user, out var state) ||
            (state.ActiveItem != item && state.VisualItem != item))
            return;

        if (state.ActiveItem == item)
            EndBlockWindow(user, state, _timing.CurTime);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<MedievalBlockStateComponent>();
        while (query.MoveNext(out var user, out var state))
        {
            // A remote client's prediction clock is ahead of the snapshot that owns this guard.
            if (!SimulatesGuard(user))
                continue;

            if (state.StanceShield is { } shield && (!CanMaintainStance(user) || !HasStanceShield(user, shield)))
                LowerStance(user, shield);

            UpdateOffBalance(user, state);

            if (state.VisualItem is not { } item)
                continue;

            if (state.ActiveItem == null)
            {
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
            else if (!IsActiveItemValid(user, item) || !CanGuard(user))
                EndBlockWindow(user, state, _timing.CurTime);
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
            EndBlockWindow(user, state, _timing.CurTime);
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
        TryComp<MedievalBlockStateComponent>(user, out var state) && GetValidStanceShield(user, state) != null;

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
            if (!visible && !visual.Hasty && !SimulatesGuard(user) && visual.CoversMeleeImpact(now, MeleeBlockGrace))
                visible = GetPotentialActiveItem(user) == visual.Item;

            if (visible)
                return new MedievalVisualGuard(GetGuardDisplayWidth(user, active.ArcDegrees), Activation: visual);
        }

        if (GetValidStanceShield(user, state) is not { } shield || GetVisualStanceArc(user, shield) is not { } arc)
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

        if (state.ActiveItem is { } item && state.ActiveFrom <= now && now < state.ActiveUntil && IsActiveItemValid(user, item) &&
            CanGuard(user) && ResolveActiveBlock(user, item) is { } active)
            return CreateActiveBlock(user, item, active.CreateProfile(), state.Hasty);
        return Stance(user, state);
    }

    private MedievalBlock? Stance(EntityUid user, MedievalBlockStateComponent state) =>
        GetValidStanceShield(user, state) is { } shield && GetStanceProfile(user, shield) is { } stance
            ? new MedievalBlock(stance, false, shield)
            : null;

    private EntityUid? GetValidStanceShield(EntityUid user, MedievalBlockStateComponent? state) =>
        state?.StanceShield is { } shield && !IsOffBalanceAt(state, _timing.CurTime) &&
        CanMaintainStance(user) && HasStanceShield(user, shield) ? shield : null;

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
        if (source == null || source == user)
            return null;
        if (_confirmedAttacker == source && _confirmedProfiles?.TryGetValue(user, out var confirmed) == true)
            return confirmed;
        if (!TryComp(source.Value, out TransformComponent? xform))
            return null;
        return GetBlockAgainst(user, _transform.GetMapCoordinates(source.Value, xform: xform));
    }

    public MedievalBlock? GetBlockAgainst(EntityUid user, MapCoordinates source, bool blockable = true, Vector2? collisionPosition = null)
    {
        if (!TryComp<MedievalBlockStateComponent>(user, out var state) ||
            Guard(user, state) is not { } block || !TryComp(user, out TransformComponent? xform))
        {
            return null;
        }

        return (!block.Active || blockable) && Covers(user, block.Profile, IncomingAngle(xform, source, collisionPosition)) ? block : null;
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
        if (TryComp<MedievalBlockStateComponent>(user, out var state) &&
            Guard(user, state) is { } guard)
        {
            // An active commitment supersedes the stance even when it fails to catch the hit.
            if (guard.Active)
                activeStart = state.ActiveFrom;
            if ((!guard.Active || blockable) && CoversRay(guard.Profile))
                atImpact = guard;
        }

        if (GetPotentialActiveItem(user, out var weaponSource) is not { } item ||
            (weaponSource ?? ResolveActiveBlock(user, item))?.CreateProfile() is not { } profile ||
            !(profile.Window > 0f) || GetGuardArc(user, profile) == 0)
        {
            return new(null, null, atImpact, activeStart, false, blockable);
        }

        var active = CreateActiveBlock(user, item, profile);
        var contact = new MedievalBlockContact(item, active, atImpact, activeStart, CoversRay(profile), blockable);
        var impact = _timing.CurTime;
        if (activeStart == null && GetKnownBlockActivation(user, state) is { } known &&
            (_net.IsClient || known.Hasty && state?.ActiveItem == known.Item && impact < known.Start && IsActiveItemValid(user, known.Item)) &&
            AcceptsMeleeActivation(contact, known, impact) && contact.Resolve(known) is { Active: true } block)
        {
            return contact with { AtImpact = block, ActiveStart = known.Start };
        }

        return contact;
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
        return float.IsFinite(distance) && distance < CloseBlockAssistRadius &&
            incoming <= AssistedBlockHalfAngle(widthDegrees, distance) + epsilon &&
            contactAngle is { } contact && double.IsFinite(contact) && contact <= half + epsilon;
    }

    public IDisposable BeginConfirmedHit(EntityUid attacker,
        IReadOnlyDictionary<EntityUid, MedievalBlock?> profiles,
        IReadOnlyDictionary<EntityUid, Angle>? impactHeadings = null,
        TimeSpan? impactTime = null)
    {
        var scope = new ConfirmedHitScope(this, _confirmedAttacker, _confirmedProfiles, _confirmedImpactHeadings, _confirmedImpactTime);
        _confirmedAttacker = attacker;
        _confirmedImpactTime = impactTime;
        _confirmedProfiles = profiles;
        _confirmedImpactHeadings = impactHeadings;
        return scope;
    }

    private sealed class ConfirmedHitScope(MedievalBlockingSystem owner, EntityUid? previousAttacker,
        IReadOnlyDictionary<EntityUid, MedievalBlock?>? previousProfiles,
        IReadOnlyDictionary<EntityUid, Angle>? previousImpactHeadings, TimeSpan? previousImpactTime) : IDisposable
    {
        public void Dispose()
        {
            owner._confirmedAttacker = previousAttacker;
            owner._confirmedImpactTime = previousImpactTime;
            owner._confirmedProfiles = previousProfiles;
            owner._confirmedImpactHeadings = previousImpactHeadings;
        }
    }

    public void LingerAfterActiveHit(EntityUid user, MedievalBlock block, TimeSpan started,
        MedievalBlockStateComponent? state = null)
    {
        if (!_net.IsServer || !block.Active || (block.Shield ?? block.Weapon) is not { } item)
            return;

        if (!Resolve(user, ref state, false) || state.ActiveFrom != started)
            return;

        var firstInterception = !state.InterceptedAttack;
        state.InterceptedAttack = true;
        var lingered = CanGuard(user) && IsActiveItemValid(user, item) && TryStartHitLinger(state, item, started, _timing.CurTime);
        if (firstInterception || lingered)
            Changed(user, state);
    }

    private static bool TryStartHitLinger(MedievalBlockStateComponent state, EntityUid item, TimeSpan started, TimeSpan now)
    {
        // Confirmation can arrive after the guard was dropped or a different guard was raised.
        if (state.LingeringAfterHit || state.ActiveItem != item || state.ActiveFrom != started || now >= state.ActiveUntil)
            return false;

        var ends = (now < state.ActiveFrom ? state.ActiveFrom : now) + ActiveBlockLinger;
        state.NextActiveBlockTime += ends - state.ActiveUntil;
        state.ActiveUntil = ends;
        state.LingeringAfterHit = true;
        return true;
    }

    private void LingerAfterDirectHit(EntityUid user, MedievalBlockStateComponent state, MedievalBlock block, EntityUid? source)
    {
        // The deferred melee path already handled this hit with its original activation timestamp.
        if (_confirmedAttacker != source || _confirmedProfiles?.ContainsKey(user) != true)
            LingerAfterActiveHit(user, block, state.ActiveFrom, state);
    }

    private SoundSpecifier GetWeaponBlockImpactSound(EntityUid weapon)
    {
        // Read the parry effect's sound without spawning its visual effect.
        if (TryComp<MeleeParryComponent>(weapon, out var parry) &&
            _prototypes.TryIndex(new EntProtoId(parry.ParryEffectSuccess), out var effect) &&
            effect.TryGetComponent<EmitSoundOnSpawnComponent>(out var emitter, EntityManager.ComponentFactory) &&
            emitter.Sound is { } sound)
        {
            return sound;
        }

        return DefaultWeaponBlockImpactSound;
    }

    // Use the frozen melee result, not a new guard check after the confirmation delay.
    // This is called once per resolved defender, even when no health damage is applied.
    private void OnMeleeImpactSound(ref MeleeImpactSoundEvent args)
    {
        var user = args.Target;
        if (_confirmedAttacker != args.Attacker ||
            _confirmedProfiles?.TryGetValue(user, out var confirmed) != true ||
            confirmed is not { } block)
            return;

        args.SuppressNormalImpact = true;
        if (_net.IsServer)
        {
            if (_confirmedImpactHeadings?.TryGetValue(user, out var heading) == true)
                PublishBlockImpact(user, block, heading);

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

    private void PublishBlockImpact(EntityUid user, MedievalBlock block, Angle heading)
    {
        if ((block.Shield ?? block.Weapon) is not { } item || TerminatingOrDeleted(user))
            return;

        // The stock sprite can still play if the defending item has since been destroyed.
        var netItem = TerminatingOrDeleted(item) ? (NetEntity?) null : GetNetEntity(item);
        RaiseNetworkEvent(new MeleeBlockImpactCueEvent(GetNetEntity(user), netItem,
            heading, block.Active, _timing.CurTime), Filter.Pvs(user, entityManager: EntityManager));
    }

    private bool IsConfirmedMeleeTarget(EntityUid user, EntityUid? source) =>
        _confirmedAttacker == source && _confirmedProfiles?.ContainsKey(user) == true;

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
            if (playDirectImpact && args.Origin is { } source &&
                TryComp<TransformComponent>(source, out var sourceTransform) &&
                TryComp<TransformComponent>(user, out var defenderTransform))
            {
                var sourcePosition = _transform.GetMapCoordinates(source, xform: sourceTransform);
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

public readonly record struct MedievalBlockActivation(EntityUid Item, TimeSpan Start, TimeSpan End, bool Hasty = false)
{
    public bool IsVisibleAt(TimeSpan now) => Start <= now && now < End;

    public bool CoversMeleeImpact(TimeSpan impact, TimeSpan grace) =>
        End > Start && Start - grace <= impact && impact < End;
}

public readonly record struct MedievalVisualGuard(int Width,
    EntityUid? StanceShield = null, MedievalBlockActivation? Activation = null);

/// <summary>Guard eligibility and directional coverage frozen at melee contact.</summary>
public readonly record struct MedievalBlockContact(EntityUid? Item, MedievalBlock? Potential,
    MedievalBlock? AtImpact, TimeSpan? ActiveStart, bool Covers, bool Blockable = true)
{
    public bool CanChange => Item != null && (Blockable && Covers || AtImpact is { Active: false });

    internal bool AcceptsActivation(MedievalBlockActivation attempt, TimeSpan impact, TimeSpan grace)
    {
        if (!CanChange || Item != attempt.Item || !attempt.CoversMeleeImpact(impact, grace))
            return false;

        // A later press can catch this hit only if the active block covers the original contact.
        return attempt.Start < impact || ActiveStart == null && Blockable && Covers;
    }

    public MedievalBlock? Resolve(MedievalBlockActivation? activation)
    {
        if (activation == null || ActiveStart != null)
            return AtImpact;

        return Blockable && Covers && Potential is { } block ? block with { Hasty = activation.Value.Hasty } : null;
    }
}
