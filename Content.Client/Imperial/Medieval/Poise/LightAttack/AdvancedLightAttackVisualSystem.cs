using System.Numerics;
using Content.Client.Viewport;
using Content.Client.Imperial.Medieval.Poise.MeleeLockOn;
using Content.Shared.GameTicking;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Imperial.ICCVar;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.Archery;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.Poise.CombatAim;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.MeleeParry;
using Content.Shared.MeleeParry.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.Timing;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.Poise.LightAttack;

/// <summary>Combines the attack, guard, parry and cursor cues into one indicator per actor.</summary>
public sealed partial class AdvancedLightAttackVisualSystem : EntitySystem
{
    private const float BowWindupArc = 45f;
    private static readonly TimeSpan BlockAfterimageDuration = TimeSpan.FromMilliseconds(440);
    private static readonly TimeSpan ParryVisualDuration = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ParryReadyDuration = TimeSpan.FromMilliseconds(300);
    private static readonly ProtoId<ShaderPrototype> GuardArcBackfillShader = "MedievalGuardCooldownBackfill";

    [Dependency] private readonly IClientGameTiming _timing = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IEyeManager _eye = default!;
    [Dependency] private readonly IInputManager _input = default!;
    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly MeleeParrySystem _parry = default!;
    [Dependency] private readonly IResourceCache _resources = default!;
    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly SpriteSystem _sprites = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly MedievalCombatAimSystem _aim = default!;
    [Dependency] private readonly MedievalBlockingSystem _blocking = default!;
    [Dependency] private readonly AdvancedAttackSystem _advanced = default!;
    [Dependency] private readonly AdvancedMeleePresentationSystem _presentation = default!;

    private readonly Dictionary<NetEntity, MsgAdvancedLightAttackCue> _remote = new();
    private readonly Dictionary<EntityUid, AttackDisplay> _attacks = new();
    private readonly HashSet<EntityUid> _actors = new();
    private readonly List<NetEntity> _remove = new();
    private readonly List<MeleeCombatIndicator> _indicators = new();
    private readonly List<MeleeParryImpactCueEvent> _parryImpacts = new();
    private readonly List<MeleeParryTrailIndicator> _parryTrails = new();
    private readonly List<MeleeBlockImpactCueEvent> _blockImpacts = new();
    private readonly List<MeleeBlockAfterimage> _blockAfterimages = new();
    private (EntityUid Actor, EntityUid? Weapon, TimeSpan Starts)? _parryReady;
    private TimeSpan _lastAimSent;
    private EntityUid? _lastAimUser;
    private Angle _lastAim;
    private MeleeIndicatorArtworkCache _artwork = default!;

    private struct AttackDisplay
    {
        public float Width;
        public float Left;
        public float Right;
        public bool Dual;
        public AttackArtSource LeftArt;
        public AttackArtSource RightArt;
        public bool Bow;
        public Angle? Heading;
    }

    private readonly record struct AttackArtSource(EntityUid? Weapon, bool Charged, AttackCueTint Tint = AttackCueTint.Default,
        float? ArcDegrees = null);

    private readonly record struct WindupCue
    {
        public required uint AttackId { get; init; }
        public required bool IsCharged { get; init; }
        public required bool ParryCounterattack { get; init; }
        public TimeSpan? FeintPauseAt { get; init; }
        public bool FeintPaused { get; init; }
        public required TimeSpan CueStarts { get; init; }
        public required TimeSpan StrikeAt { get; init; }
        public required TimeSpan GameplayStrikeAt { get; init; }
        public required TimeSpan ChargeEnds { get; init; }
        public required TimeSpan MaximumChargeEnd { get; init; }
        public required TimeSpan StrikeCueStarts { get; init; }
        public required float? NpcHeavyArc { get; init; }
        public float? SkillAttackArc { get; init; }
    }

    public override void Initialize()
    {
        base.Initialize();
        UpdatesBefore.Add(typeof(MedievalCombatAimSystem));
        UpdatesAfter.Add(typeof(TransformSystem));
        UpdatesAfter.Add(typeof(MeleeLockOnTrackingSystem));
        UpdatesBefore.Add(typeof(SpriteSystem));
        SubscribeLocalEvent<AdvancedLightAttackCueReceivedEvent>(OnCue);
        SubscribeNetworkEvent<MeleeParryImpactCueEvent>(OnParryImpact);
        SubscribeNetworkEvent<MeleeBlockImpactCueEvent>(OnBlockImpact);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        SubscribeLocalEvent<LocalPlayerAttachedEvent>(OnLocalPlayerAttached);

        _artwork = new MeleeIndicatorArtworkCache(_resources, _prototypes);
        SubscribeLocalEvent<MeleeIndicatorStyleComponent, ComponentStartup>(OnStyleStartup);
        SubscribeLocalEvent<MeleeIndicatorStyleComponent, ComponentShutdown>(OnStyleShutdown);
        SubscribeLocalEvent<MeleeIndicatorStyleComponent, AfterAutoHandleStateEvent>(OnStyleState);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnArtworkPrototypesReloaded);
        _config.OnValueChanged(ICCVars.MeleeIndicatorCharacterArtwork, OnArtworkPreferenceChanged);
        _net.Disconnect += OnDisconnect;
        _overlays.AddOverlay(new MeleeCombatIndicatorOverlay(_indicators, _blockAfterimages, _parryTrails,
            _prototypes.Index(GuardArcBackfillShader).Instance()));
    }

    private void OnParryImpact(MeleeParryImpactCueEvent args) => _parryImpacts.Add(args);

    private void OnBlockImpact(MeleeBlockImpactCueEvent args) => _blockImpacts.Add(args);

    private void OnStyleStartup(EntityUid uid, MeleeIndicatorStyleComponent style, ComponentStartup args)
        => _artwork.Update(uid, style);

    private void OnStyleShutdown(EntityUid uid, MeleeIndicatorStyleComponent style, ComponentShutdown args)
        => _artwork.Remove(uid);

    private void OnStyleState(EntityUid uid, MeleeIndicatorStyleComponent style, ref AfterAutoHandleStateEvent args)
        => _artwork.Update(uid, style);

    private void OnArtworkPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (!args.WasModified<MeleeIndicatorStylePrototype>())
            return;

        _artwork.Clear();
        var styles = EntityManager.AllEntityQueryEnumerator<MeleeIndicatorStyleComponent>();
        while (styles.MoveNext(out var uid, out var style))
            _artwork.Update(uid, style);
    }

    private void OnLocalPlayerAttached(LocalPlayerAttachedEvent args)
        => SendArtworkPreference(args.Entity, _config.GetCVar(ICCVars.MeleeIndicatorCharacterArtwork));

    private void OnArtworkPreferenceChanged(bool useCharacterArtwork)
    {
        if (_players.LocalEntity is { } character)
            SendArtworkPreference(character, useCharacterArtwork);
    }

    private void SendArtworkPreference(EntityUid character, bool useCharacterArtwork)
    {
        if (_net.IsConnected && !TerminatingOrDeleted(character))
            RaiseNetworkEvent(new SetMeleeIndicatorArtworkEvent(GetNetEntity(character), useCharacterArtwork));
    }

    public override void Update(float frameTime)
    {
        if (!_timing.IsFirstTimePredicted || _players.LocalEntity is not { } user ||
            !_aim.ControlsFacing(user) || GetCursorHeading(user) is not { } heading)
        {
            if (_timing.IsFirstTimePredicted)
                _lastAimUser = null;
            return;
        }

        // Existing attack input already validates and transmits per-weapon cursor positions.
        // This tiny event also keeps a guard steerable when no attack input is active.
        if (_lastAimUser == user &&
            _timing.RealTime - _lastAimSent < TimeSpan.FromMilliseconds(100) &&
            Math.Abs(Angle.ShortestDistance(_lastAim, heading).Degrees) < 0.5)
            return;

        _lastAimUser = user;
        _lastAim = heading;
        _lastAimSent = _timing.RealTime;
        RaisePredictiveEvent(new MedievalCombatAimEvent(heading));
    }

    private Angle? GetCursorHeading(EntityUid user, MapCoordinates? actorCoordinates = null)
    {
        var screen = _input.MouseScreenPosition;
        if (!screen.IsValid)
            return null;

        var cursor = _eye.MainViewport is ScalingViewport { HasVisualCameraOffset: true } viewport
            ? viewport.LogicalScreenToMap(screen.Position)
            : _eye.PixelToMap(screen);
        var actor = actorCoordinates ?? _transform.GetMapCoordinates(user);
        var delta = cursor.Position - actor.Position;
        return cursor.MapId == actor.MapId && delta.LengthSquared() > 0.000001f
            ? delta.ToWorldAngle()
            : null;
    }

    private void OnCue(AdvancedLightAttackCueReceivedEvent args) => Accept(args.Message);

    private void Accept(MsgAdvancedLightAttackCue message)
    {
        if (_remote.TryGetValue(message.Weapon, out var current) && message.Revision <= current.Revision)
            return;
        if (!_presentation.Accept(message))
            return;
        _remote[message.Weapon] = message;
    }

    public override void FrameUpdate(float frameTime)
    {
        var observerTime = AdvancedMeleePresentationTimeline.ObserverTime(_timing);
        var serverRealTime = _timing.Paused ? TimeSpan.Zero : _timing.ServerTime;
        var local = _players.LocalEntity;
        TimeSpan? inputTime = !_timing.Paused && local != null ? _timing.CurTime : null;
        var parryWindowMode = (MeleeIndicatorParryWindowMode)_config.GetCVar(ICCVars.MeleeIndicatorParryWindow);
        var defaultParryDuration = parryWindowMode == MeleeIndicatorParryWindowMode.AllParryable
            ? _parry.DefaultParryDuration
            : TimeSpan.Zero;

        BeginIndicatorRuntimeFrame();
        _attacks.Clear();
        var weapons = EntityQueryEnumerator<AdvancedLightAttackComponent>();
        while (weapons.MoveNext(out var weapon, out var attack))
        {
            if (attack.Attacker is not { } user || !CanDisplay(user))
                continue;
            var netWeapon = GetNetEntity(weapon);
            if (_players.LocalEntity == user)
            {
                // The server can replace a strike before the owner's predicted state is reconciled.
                if (_remote.TryGetValue(netWeapon, out var ownerCue) &&
                    ownerCue.Attacker == GetNetEntity(user) && ownerCue.AttackId >= attack.AttackId)
                    continue;

                _remote.Remove(netWeapon);
                if (!AdvancedAttackSystem.IsPending(attack))
                    continue;

                var presentation = new WindupCue
                {
                    AttackId = attack.AttackId,
                    IsCharged = attack.IsCharged,
                    ParryCounterattack = attack.ParryCounterattack,
                    FeintPauseAt = attack.FeintPauseAt,
                    FeintPaused = attack.Phase == AdvancedLightAttackPhase.FeintPaused,
                    CueStarts = attack.CueStarts,
                    StrikeAt = attack.Strikes,
                    GameplayStrikeAt = attack.Strikes,
                    ChargeEnds = attack.ChargeEnds,
                    MaximumChargeEnd = attack.MaximumChargeEnd,
                    StrikeCueStarts = attack.StrikeCueStarts,
                    NpcHeavyArc = attack.NpcHeavyArc,
                    SkillAttackArc = attack.SkillAttackSettings?.RaycastArcDegrees,
                };
                var now = _timing.CurTime;
                Present((weapon, attack), user, presentation, now, now, defaultParryDuration);
                continue;
            }

            if (attack.ServerSimulationSample > observerTime ||
                _remote.TryGetValue(netWeapon, out var current) && attack.Revision <= current.Revision)
                continue;

            // Replicated state also covers actors that enter view after the direct message.
            Accept(new MsgAdvancedLightAttackCue
            {
                Weapon = netWeapon,
                Attacker = GetNetEntity(user),
                AttackId = attack.AttackId,
                Revision = attack.Revision,
                Phase = attack.Phase,
                Started = attack.Started,
                CueStarts = attack.CueStarts,
                Strikes = attack.Strikes,
                ChargeEnds = attack.ChargeEnds,
                MaximumChargeEnd = attack.MaximumChargeEnd,
                StrikeCueStarts = attack.StrikeCueStarts,
                ServerRealSample = attack.ServerRealSample,
                ServerSimulationSample = attack.ServerSimulationSample,
                IsCharged = attack.IsCharged,
                ParryCounterattack = attack.ParryCounterattack,
                FeintPauseAt = attack.FeintPauseAt,
                NpcHeavyArc = attack.NpcHeavyArc,
                SkillAttackArc = attack.SkillAttackSettings?.RaycastArcDegrees,
                SkillWindupOpen = attack.SkillWindupOpen,
                PresentationState = attack.PresentationState,
                PresentationStrike = attack.PresentationStrike,
                Presentation = attack.Presentation,
            });
        }

        var incomingParryDuration = defaultParryDuration;
        if (parryWindowMode == MeleeIndicatorParryWindowMode.IncomingWhenReady &&
            inputTime.HasValue && local is { } defender)
            incomingParryDuration = _parry.GetReadyParryDuration(defender);

        _remove.Clear();
        foreach (var (weapon, cue) in _remote)
        {
            if (!TryGetEntityData(weapon, out var item, out var weaponMeta) ||
                weaponMeta.EntityLifeStage >= EntityLifeStage.Terminating)
            {
                if (observerTime > cue.ServerSimulationSample + TimeSpan.FromSeconds(10))
                    _remove.Add(weapon);
                continue;
            }

            if (cue.PresentationState == AdvancedMeleeVisualState.Cancelled ||
                (weaponMeta.Flags & MetaDataFlags.Detached) != 0)
                continue;

            if (_presentation.HasPresented(cue, out var timeline))
                continue;

            if (!TryGetEntityData(cue.Attacker, out var actor, out var actorMeta) || !CanDisplay(actor.Value, actorMeta))
                continue;

            var (attackTime, defenseTime) = AdvancedMeleePresentationSystem.GetWindupTimes(cue, timeline, observerTime,
                serverRealTime, inputTime);

            // The existing presentation system runs immediately after this system.
            // Do not draw the completed arc on the frame its scheduled swing is due.
            if (inputTime.HasValue && actor.Value != local && timeline != null &&
                timeline.Message == cue && timeline.PredictedSwingDue(attackTime, defenseTime))
                continue;

            var strike = cue.PresentationState == AdvancedMeleeVisualState.None ? cue.Strikes : cue.PresentationStrike;
            var phase = cue.Phase == AdvancedLightAttackPhase.Recovery && cue.PresentationState != AdvancedMeleeVisualState.None
                ? AdvancedLightAttackPhase.Windup
                : cue.Phase;
            if (!AdvancedAttackSystem.IsPending(phase))
                continue;

            var presentation = new WindupCue
            {
                AttackId = cue.AttackId,
                IsCharged = cue.IsCharged,
                ParryCounterattack = cue.ParryCounterattack,
                FeintPauseAt = cue.FeintPauseAt,
                FeintPaused = phase == AdvancedLightAttackPhase.FeintPaused,
                CueStarts = cue.CueStarts,
                StrikeAt = strike,
                GameplayStrikeAt = cue.Strikes,
                ChargeEnds = cue.ChargeEnds,
                MaximumChargeEnd = cue.MaximumChargeEnd,
                StrikeCueStarts = cue.StrikeCueStarts,
                NpcHeavyArc = cue.NpcHeavyArc,
                SkillAttackArc = cue.SkillAttackArc,
            };
            var pendingSnapshotTime = cue.PresentationState == AdvancedMeleeVisualState.Confirmed ? (TimeSpan?)null : observerTime;
            Present(item.Value, actor.Value, presentation, attackTime, defenseTime, incomingParryDuration, pendingSnapshotTime);
        }

        foreach (var netWeapon in _remove)
            _remote.Remove(netWeapon);

        CollectBowWindups(observerTime);
        CollectRangedWindups(observerTime);
        CollectIndicators(observerTime);
        EndIndicatorRuntimeFrame();
    }

    private void CollectBowWindups(TimeSpan observerTime)
    {
        var bows = EntityQueryEnumerator<MedievalBowChargeComponent, MetaDataComponent>();
        while (bows.MoveNext(out var bow, out var charge, out var metadata))
        {
            if (charge.Crossbow)
            {
                CollectCrossbowWindup(bow, charge, metadata, observerTime);
                continue;
            }

            if (!charge.IsCharging || charge.ChargingUser is not { } user || !CanDisplay(bow, metadata))
                continue;

            var now = PresentationTime(user, observerTime);
            var queued = charge.QueuedShot;
            if (now < charge.ChargeStartTime || queued is { } expired && now >= expired.FiresAt)
                continue;

            var chargeSample = queued is { } release && release.ChargeEnds < now ? release.ChargeEnds : now;
            var elapsed = (chargeSample - charge.ChargeStartTime).TotalSeconds;
            var tint = user == _players.LocalEntity && (float)elapsed < charge.MinChargeTime
                ? AttackCueTint.BelowMinimumCharge
                : AttackCueTint.RangedCharge;
            var progress = charge.MaxChargeTime <= 0f ? 1f : Math.Clamp((float)(elapsed / charge.MaxChargeTime), 0f, 1f);
            Angle? heading = null;
            if (queued is { } shot)
            {
                heading = shot.Aim.Direction;
                if (now >= shot.ReleaseCueStarts)
                {
                    tint = AttackCueTint.Strike;
                    progress = DefenseProgress(now, shot.ReleaseCueStarts, shot.FiresAt);
                }
            }

            var art = new AttackArtSource(bow, true, tint, BowWindupArc);
            _attacks[user] = new AttackDisplay
            {
                Width = BowWindupArc,
                Left = progress,
                Right = progress,
                LeftArt = art,
                RightArt = art,
                Bow = true,
                Heading = heading,
            };
        }
    }

    private void CollectRangedWindups(TimeSpan observerTime)
    {
        var query = EntityQueryEnumerator<RangedAttackWindupComponent, MetaDataComponent>();
        while (query.MoveNext(out var user, out var windup, out var metadata))
        {
            if (windup.Pending is not { } attack || !CanDisplay(user, metadata))
                continue;

            var now = PresentationTime(user, observerTime);
            if (now < attack.Starts || now >= attack.ReleasesAt)
                continue;

            if (attack.Animation == NpcRangedWindupAnimation.Magic)
                continue;

            var releaseCue = now >= attack.ReleaseCueStarts;
            if (!releaseCue && attack.Animation != NpcRangedWindupAnimation.Bow)
                continue;

            var progress = releaseCue
                ? DefenseProgress(now, attack.ReleaseCueStarts, attack.ReleasesAt)
                : DefenseProgress(now, attack.Starts, attack.ReleaseCueStarts);
            var tint = releaseCue ? AttackCueTint.Strike : AttackCueTint.RangedCharge;
            var art = new AttackArtSource(user, false, tint, windup.CueArc);
            _attacks[user] = new AttackDisplay
            {
                Width = windup.CueArc,
                Left = progress,
                Right = progress,
                LeftArt = art,
                RightArt = art,
                Heading = attack.UseAimHeading ? attack.Aim.Direction : null,
            };
        }
    }

    private void CollectCrossbowWindup(EntityUid weapon, MedievalBowChargeComponent charge, MetaDataComponent metadata,
        TimeSpan observerTime)
    {
        if (charge.ChargingUser is not { } shooter || charge.QueuedShot is not { } shot || !CanDisplay(weapon, metadata))
            return;

        var now = PresentationTime(shooter, observerTime);
        if (now < shot.ReleaseCueStarts || now >= shot.FiresAt)
            return;

        var progress = DefenseProgress(now, shot.ReleaseCueStarts, shot.FiresAt);
        var art = new AttackArtSource(weapon, true, AttackCueTint.Strike, BowWindupArc);
        _attacks.TryGetValue(shooter, out var display);
        display.Bow = true;
        display.Heading = shot.Aim.Direction;
        SetWindupProgress(shooter, now, progress, art, ref display, !HasComp<GunRequiresWieldComponent>(weapon));
        _attacks[shooter] = display;
    }

    private void Present(Entity<AdvancedLightAttackComponent?> weapon, EntityUid user, in WindupCue cue, TimeSpan now,
        TimeSpan defenseTime, TimeSpan parryDuration, TimeSpan? snapshotTime = null)
    {
        var (cueTime, feintPaused) = AdvancedMeleePresentationTimeline.SampleWindup(now, cue.StrikeAt,
            cue.FeintPauseAt, cue.IsCharged, cue.FeintPaused, snapshotTime);
        if (cueTime < cue.CueStarts || cueTime >= cue.StrikeAt && !feintPaused)
            return;

        if (!Resolve(weapon, ref weapon.Comp, false) || !TryComp<MeleeWeaponComponent>(weapon, out var melee))
            return;

        var strikeCue = cue.IsCharged && cueTime >= cue.StrikeCueStarts;
        // Hold the charge fill during release preparation. Early release changes
        // the deadline without changing the scale of the first cue.
        var start = strikeCue ? cue.StrikeCueStarts : cue.CueStarts;
        var end = cue.IsCharged && !strikeCue ? cue.MaximumChargeEnd : cue.StrikeAt;
        var sample = cue.IsCharged && !strikeCue && cueTime > cue.ChargeEnds ? cue.ChargeEnds : cueTime;
        var progress = end <= start ? 1f :
            Math.Clamp((float)((sample - start).TotalSeconds / (end - start).TotalSeconds), 0f, 1f);
        var width = cue.SkillAttackArc ?? cue.NpcHeavyArc ?? _advanced.GetAttackArc(weapon.Comp, melee, cue.IsCharged);
        _attacks.TryGetValue(user, out var display);

        var npcHeavy = cue.NpcHeavyArc.HasValue;
        var tint = AttackCueTint.Default;
        // Ordinary final windups share the existing predicted swing deadline.
        // Charging, known feints and special counterattacks keep their phase timing.
        var synchronizedStrike = (!cue.IsCharged || strikeCue) &&
            !cue.ParryCounterattack && !cue.FeintPauseAt.HasValue && !feintPaused;
        if (feintPaused)
        {
            tint = AttackCueTint.FeintPaused;
        }
        else if (synchronizedStrike)
        {
            var synchronized = AdvancedMeleePresentationTimeline.SampleSynchronizedStrike(start,
                cue.GameplayStrikeAt, cueTime, defenseTime, parryDuration);
            progress = synchronized.Progress;
            tint = synchronized.Complete ? AttackCueTint.AwaitingStrike :
                synchronized.ParryWindowOpen && melee.ParryAble ? AttackCueTint.ParryWindow : AttackCueTint.Strike;
        }
        else if (!cue.IsCharged || strikeCue)
        {
            var untilStrike = cue.GameplayStrikeAt - defenseTime;
            var parryWindowOpen = !cue.ParryCounterattack && untilStrike > TimeSpan.Zero && untilStrike < parryDuration;
            tint = parryWindowOpen && melee.ParryAble ? AttackCueTint.ParryWindow : AttackCueTint.Strike;
        }
        else if (user == _players.LocalEntity && cueTime < weapon.Comp.MinimumChargeEnd)
        {
            tint = AttackCueTint.BelowMinimumCharge;
        }

        var art = new AttackArtSource(weapon.Owner, cue.IsCharged || npcHeavy, tint, width);
        SetWindupProgress(user, now, progress, art, ref display, splitHands: true);
        _attacks[user] = display;
        SampleIndicatorRuntimeAttack(weapon.Owner, user, cue, now, defenseTime, parryDuration,
            melee.ParryAble, synchronizedStrike, tint, progress);
    }

    private void SetWindupProgress(EntityUid user, TimeSpan now, float progress, AttackArtSource art,
        ref AttackDisplay display, bool splitHands)
    {
        var width = art.ArcDegrees ?? 0f;
        if (splitHands && art.Weapon is { } weapon && TryGetDualSide(user, weapon, now, ref width, out var rightSide, out var otherArt))
        {
            display.Dual = true;
            if (rightSide)
            {
                SetHand(ref display.Right, ref display.RightArt);
                if (display.LeftArt.Weapon == null)
                    display.LeftArt = otherArt;
            }
            else
            {
                SetHand(ref display.Left, ref display.LeftArt);
                if (display.RightArt.Weapon == null)
                    display.RightArt = otherArt;
            }
        }
        else
        {
            display.Left = display.Right = progress;
            display.LeftArt = display.RightArt = art;
        }

        display.Width = MathF.Max(display.Width, width);

        void SetHand(ref float handProgress, ref AttackArtSource handArt)
        {
            if (progress >= handProgress)
            {
                handProgress = progress;
                handArt = art;
            }
        }
    }

    private bool TryGetDualSide(EntityUid user, EntityUid weapon, TimeSpan now, ref float width, out bool right,
        out AttackArtSource otherArt)
    {
        right = false;
        otherArt = default;
        if (weapon == user || !TryComp<HandsComponent>(user, out var hands))
            return false;

        var handsEntity = (user, hands);
        (string Id, HandLocation Location)? attackHand = null;
        (EntityUid Item, string HandId, HandLocation Location, MeleeWeaponComponent? Melee)? otherWeapon = null;
        foreach (var handId in _hands.EnumerateHands(handsEntity))
        {
            if (!_hands.TryGetHand(handsEntity, handId, out var hand) ||
                !_containers.TryGetContainer(user, handId, out var container))
                continue;

            var items = container.ContainedEntities;
            if (items.Count == 0)
                continue;

            var held = items[0];
            var location = hand.Value.Location;
            if (held == weapon)
                attackHand = (handId, location);
            else if (otherWeapon == null && !HasComp<VirtualItemComponent>(held))
            {
                if (CompOrNull<MedievalBowChargeComponent>(held) is { Crossbow: true })
                {
                    if (!HasComp<GunRequiresWieldComponent>(held))
                        otherWeapon = (held, handId, location, null);
                }
                else if (TryComp<MeleeWeaponComponent>(held, out var melee) && !melee.MustBeEquippedToUse)
                    otherWeapon = (held, handId, location, melee);
            }

            if (attackHand != null && otherWeapon != null)
                break;
        }

        if (attackHand is not { } attack || otherWeapon is not { } partner)
            return false;

        // Left and right take priority over the hand order used by non-human bodies.
        right = attack.Location != partner.Location
            ? attack.Location == HandLocation.Right || partner.Location == HandLocation.Left
            : string.CompareOrdinal(attack.Id, partner.HandId) > 0;

        if (partner.Melee is not { } partnerMelee)
        {
            width = MathF.Max(width, BowWindupArc);
            otherArt = new AttackArtSource(partner.Item, true, ArcDegrees: BowWindupArc);
            return true;
        }

        var otherCharged = false;
        if (TryComp<AdvancedLightAttackComponent>(partner.Item, out var other))
        {
            otherCharged = other.Attacker == user && other.IsCharged &&
                AdvancedAttackSystem.IsPending(other);
            if (_players.LocalEntity != user && _remote.TryGetValue(GetNetEntity(partner.Item), out var cue) &&
                cue.Attacker == GetNetEntity(user))
            {
                otherCharged = cue.IsCharged && cue.PresentationState != AdvancedMeleeVisualState.Cancelled &&
                    now >= cue.Started && (now < cue.Strikes || cue.Phase == AdvancedLightAttackPhase.FeintPaused);
            }
            width = MathF.Max(width, _advanced.GetAttackArc(other, partnerMelee, otherCharged));
        }
        else
        {
            width = MathF.Max(width, (float)partnerMelee.Angle.Degrees);
        }

        otherArt = new AttackArtSource(partner.Item, otherCharged);
        return true;
    }

    private bool CanDisplay(EntityUid user, MetaDataComponent? metadata = null)
    {
        if (!Resolve(user, ref metadata, false))
            return false;

        return metadata.EntityLifeStage < EntityLifeStage.Terminating && !metadata.EntityPaused &&
            (metadata.Flags & MetaDataFlags.Detached) == 0;
    }

    private void CollectIndicators(TimeSpan observerTime)
    {
        _indicators.Clear();
        CollectParryTrails(observerTime);
        CollectBlockAfterimages(observerTime);
        _actors.Clear();
        foreach (var user in _attacks.Keys)
            _actors.Add(user);
        _blocking.AddEarlyBlockCueActors(_actors, observerTime);
        var guards = EntityQueryEnumerator<MedievalBlockStateComponent>();
        while (guards.MoveNext(out var user, out var guard))
        {
            var now = PresentationTime(user, observerTime);
            var isLocal = user == _players.LocalEntity;
            var (_, offBalanceEnd) = _blocking.GetOffBalancePresentationInterval(guard);
            var hasActiveVisual = guard.VisualItem != null && guard.ActiveUntil > now;
            var hasLocalCooldown = isLocal && guard.NextActiveBlockTime > now;
            var hasHeldVisual = guard.BlockInputHeld && _blocking.UsesGuardPower(user);
            if (guard.StanceShield != null || hasActiveVisual || hasHeldVisual || now < offBalanceEnd || hasLocalCooldown)
                _actors.Add(user);
        }

        var parries = EntityQueryEnumerator<MeleeParryStorageComponent>();
        while (parries.MoveNext(out var user, out var parry))
        {
            if (parry.VisualEnds > PresentationTime(user, observerTime))
                _actors.Add(user);
        }

        UpdateParryReady();
        if (_parryReady is { } readyCue)
            _actors.Add(readyCue.Actor);

        var loopTime = _timing.RealTime.TotalSeconds;
        foreach (var user in _actors)
        {
            if (!CanDisplay(user) || !TryComp<SpriteComponent>(user, out var sprite) || !sprite.Visible)
                continue;

            var now = PresentationTime(user, observerTime);
            var parrying = TryComp<MeleeParryStorageComponent>(user, out var parry) &&
                now >= parry.VisualStarts && now < parry.VisualEnds;
            var characterArtwork = _artwork.CharacterArtwork(user);
            TryComp<MedievalBlockStateComponent>(user, out var blockState);
            var guardPower = _blocking.UsesGuardPower(user);
            // Guard Power recovery belongs to the HUD. Do not suppress the real
            // active guard or attack cue with the old failed-block recovery arc.
            var offBalance = guardPower ? null : GetOffBalanceArc(blockState, now, characterArtwork);
            var guard = parrying || offBalance != null ? null : _blocking.GetVisualGuard(user, now);
            var activation = guard?.Activation;
            var defenseProgress = parrying
                ? DefenseProgress(now, parry!.VisualStarts, parry.VisualEnds)
                : activation is { } block
                    ? DefenseProgress(now, block.Start, block.End)
                    : 0f;
            var guardWidth = guard?.Width ?? 0;
            var hasAttack = _attacks.TryGetValue(user, out var attack) &&
                (guardPower || activation == null && offBalance == null);
            var degradedGuard = guardPower && activation != null && _blocking.IsOffBalanceAt(user, now);
            var cooldown = user == _players.LocalEntity && activation == null
                ? GetGuardCooldownRemaining(blockState, now)
                : null;
            Texture? parryReady = null;
            if (_parryReady is { } ready && ready.Actor == user)
            {
                var readyArtwork = characterArtwork ?? _artwork.EquipmentArtwork(ready.Weapon);
                parryReady = readyArtwork.General.ParryReady.AtProgress(
                    DefenseProgress(now, ready.Starts, ready.Starts + ParryReadyDuration)).Texture;
            }

            var hasDefense = parrying || guardWidth > 0 || cooldown != null || offBalance != null;
            if (!hasDefense && !hasAttack && parryReady == null)
                continue;

            var xform = Transform(user);
            var (center, heading) = _transform.GetWorldPositionRotation(xform);
            var height = GetBodyHeight(user, sprite);
            var defenseItem = parrying ? parry!.VisualWeapon : activation?.Item ?? guard?.HeldItem ?? guard?.StanceShield;

            var cursor = user == _players.LocalEntity && ShouldDisplayDefenseCursor(user, guardWidth, hasAttack, parrying)
                ? GetCursorHeading(user, new MapCoordinates(center, xform.MapID))
                : null;
            var leftArtwork = characterArtwork ?? _artwork.EquipmentArtwork(attack.LeftArt.Weapon);
            var rightArtwork = attack.RightArt.Weapon == attack.LeftArt.Weapon
                ? leftArtwork
                : characterArtwork ?? _artwork.EquipmentArtwork(attack.RightArt.Weapon);
            var defenseArtwork = characterArtwork ?? _artwork.EquipmentArtwork(defenseItem);
            var pointer = cursor != null
                ? (characterArtwork ?? _artwork.EquipmentArtwork(_hands.GetActiveItem(user))).General.Pointer
                    .AtLoopTime(loopTime).Texture
                : null;
            var guardHeading = guard != null || offBalance != null
                ? _aim.GetGuardHeading(xform, heading)
                : Angle.Zero;
            var attackHeading = (attack.Bow ? cursor : null) ?? attack.Heading ?? heading;
            _indicators.Add(new MeleeCombatIndicator(xform.MapID, center, height, attackHeading,
                guardHeading, guardWidth, parrying, activation != null,
                activation is { Hasty: true } preparing && now < preparing.Start, defenseProgress,
                guardPower, degradedGuard, offBalance, cooldown,
                hasAttack ? MedievalCombatAimSystem.AttackDisplayWidth(attack.Width) : 0,
                attack.LeftArt.ArcDegrees, attack.RightArt.ArcDegrees,
                attack.Left, attack.Right, attack.LeftArt.Tint, attack.RightArt.Tint, attack.Dual, cursor,
                leftArtwork.ForAttack(attack.LeftArt.Charged), rightArtwork.ForAttack(attack.RightArt.Charged),
                defenseArtwork.General, pointer, parryReady, loopTime));
            SampleIndicatorRuntimeDraw(user, attack, hasAttack);
        }
    }

    private bool ShouldDisplayDefenseCursor(EntityUid user, int guardWidth, bool hasAttack, bool parrying)
    {
        if (guardWidth > 0 || hasAttack)
            return true;

        return parrying && MedievalCombatAimSystem.GuardCoverage(_parry.GetParryArc(user)) > 0;
    }

    private void UpdateParryReady()
    {
        var now = _timing.CurTime;
        if (_players.LocalEntity is not { } actor || !TryComp<MeleeParryStorageComponent>(actor, out var parry))
        {
            _parryReady = null;
            return;
        }

        // A zero deadline means there was no cooldown or a perfect parry cleared it.
        if (parry.NextParryTime > TimeSpan.Zero &&
            now >= parry.NextParryTime && now < parry.NextParryTime + ParryReadyDuration)
        {
            _parryReady = (actor, parry.VisualWeapon, parry.NextParryTime);
        }
        else if (_parryReady is { } ready &&
            (ready.Actor != actor || now < ready.Starts || now >= ready.Starts + ParryReadyDuration))
        {
            _parryReady = null;
        }
    }

    private MeleeOffBalanceArc? GetOffBalanceArc(MedievalBlockStateComponent? state, TimeSpan now,
        MeleeIndicatorArtwork? characterArtwork)
    {
        if (state == null)
            return null;

        var (start, end) = _blocking.GetOffBalancePresentationInterval(state);
        if (now < start || now >= end)
            return null;

        var progress = DefenseProgress(now, start, end);
        var artwork = characterArtwork ?? _artwork.EquipmentArtwork(state.VisualItem);
        var width = Math.Max(MedievalCombatAimSystem.GuardStep, state.BlockDisplayWidth);
        return new MeleeOffBalanceArc(width, progress, artwork.General.ActiveGuard);
    }

    private static float? GetGuardCooldownRemaining(MedievalBlockStateComponent? state, TimeSpan now) =>
        state != null && state.ActiveUntil <= now && now < state.NextActiveBlockTime
            ? 1f - DefenseProgress(now, state.ActiveFrom, state.NextActiveBlockTime)
            : null;

    private void CollectParryTrails(TimeSpan observerTime)
    {
        _parryTrails.Clear();
        for (var i = _parryImpacts.Count - 1; i >= 0; i--)
        {
            var cue = _parryImpacts[i];
            // Confirmed contact belongs to the snapshot timeline even for the local defender.
            var start = cue.Impact > cue.ParryStart ? cue.Impact : cue.ParryStart;
            var end = cue.ParryStart + ParryVisualDuration;
            if (observerTime >= end)
            {
                _parryImpacts.RemoveAt(i);
                continue;
            }

            if (observerTime < start || !TryGetEntityData(cue.Defender, out var defender, out var metadata))
                continue;

            var user = defender.Value;
            if (!CanDisplay(user, metadata) || CompOrNull<SpriteComponent>(user) is not { Visible: true } sprite)
                continue;

            TryGetEntity(cue.Weapon, out var weapon);
            var artwork = _artwork.CharacterArtwork(user) ?? _artwork.EquipmentArtwork(weapon);
            var texture = artwork.General.ParryTrail.AtProgress(DefenseProgress(observerTime, start, end)).Texture;
            var xform = Transform(user);
            _parryTrails.Add(new MeleeParryTrailIndicator(xform.MapID, _transform.GetWorldPosition(xform),
                GetBodyHeight(user, sprite), cue.Heading, texture));
        }
    }

    private void CollectBlockAfterimages(TimeSpan observerTime)
    {
        _blockAfterimages.Clear();
        for (var i = _blockImpacts.Count - 1; i >= 0; i--)
        {
            var cue = _blockImpacts[i];
            var end = cue.Start + BlockAfterimageDuration;
            if (observerTime >= end)
            {
                _blockImpacts.RemoveAt(i);
                continue;
            }

            if (observerTime < cue.Start || !TryGetEntityData(cue.Defender, out var defender, out var metadata))
                continue;

            var user = defender.Value;
            if (!CanDisplay(user, metadata) || CompOrNull<SpriteComponent>(user) is not { Visible: true } sprite)
                continue;

            EntityUid? item = null;
            if (cue.Item is { } netItem)
                TryGetEntity(netItem, out item);
            var artwork = _artwork.CharacterArtwork(user) ?? _artwork.EquipmentArtwork(item);
            var progress = DefenseProgress(observerTime, cue.Start, end);
            var trail = artwork.General.BlockTrail;
            var texture = trail.AtProgress(progress).Texture;
            var tint = _artwork.IsDefaultBlockTrail(trail)
                ? MeleeCombatIndicatorOverlay.GetGuardFillTint(cue.Active)
                : Color.White;
            var xform = Transform(user);
            _blockAfterimages.Add(new MeleeBlockAfterimage(xform.MapID, _transform.GetWorldPosition(xform),
                GetBodyHeight(user, sprite), cue.Heading, texture, progress, tint, cue.Active));
        }
    }

    private float GetBodyHeight(EntityUid user, SpriteComponent sprite)
    {
        // Use the body layer even when armor hides it. Composite sprite bounds include held items and markings.
        SpriteComponent.Layer? body;
        if (HasComp<HumanoidAppearanceComponent>(user))
            _sprites.TryGetLayer((user, sprite), HumanoidVisualLayers.Chest, out body, false);
        else
            _sprites.TryGetLayer((user, sprite), 0, out body, false);

        var height = body is { PixelSize.Y: > 0 }
            ? body.PixelSize.Y * MathF.Abs(body.Scale.Y) / EyeManager.PixelsPerMeter
            : 1f;
        height *= MathF.Abs(sprite.Scale.Y);
        return float.IsFinite(height) && height > 0f ? height : 1f;
    }

    internal static float DefenseProgress(TimeSpan now, TimeSpan start, TimeSpan end)
    {
        return end > start ? Math.Clamp((float)((now - start) / (end - start)), 0f, 1f) : 0f;
    }

    private TimeSpan PresentationTime(EntityUid user, TimeSpan observerTime)
    {
        return _players.LocalEntity == user ? _timing.CurTime : observerTime;
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        FinishIndicatorRuntimeTest("round restart or disconnect");
        _presentation.Clear();
        _remote.Clear();
        _attacks.Clear();
        _indicators.Clear();
        _parryImpacts.Clear();
        _parryTrails.Clear();
        _blockImpacts.Clear();
        _blockAfterimages.Clear();
        _parryReady = null;
        _lastAimUser = null;
    }

    private void OnDisconnect(object? sender, NetDisconnectedArgs args)
    {
        _artwork.Clear();
        OnRoundRestart(new RoundRestartCleanupEvent());
    }

    public override void Shutdown()
    {
        _net.Disconnect -= OnDisconnect;
        _config.UnsubValueChanged(ICCVars.MeleeIndicatorCharacterArtwork, OnArtworkPreferenceChanged);
        _overlays.RemoveOverlay<MeleeCombatIndicatorOverlay>();
        OnRoundRestart(new RoundRestartCleanupEvent());
        base.Shutdown();
    }
}
