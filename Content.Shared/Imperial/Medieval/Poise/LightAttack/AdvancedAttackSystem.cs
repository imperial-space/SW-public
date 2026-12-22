using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.Poise.CombatAim;
using Content.Shared.Imperial.Medieval.NPCCombat;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Linq;
using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Poise.MeleeLockOn;
using Robust.Shared.Map;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Imperial.Medieval.ChargedAttack;
using Content.Shared.NPC;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

/// <summary>
/// Predictable per-weapon state machine for light and heavy attacks. Preparation never spends
/// recovery, hand selection never completes an attack, and the original stamina
/// cost is paid when the visible windup begins.
/// </summary>
public sealed partial class AdvancedAttackSystem : EntitySystem
{
    public const float InputDelay = 0.066f;

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedStaminaSystem _stamina = default!;
    [Dependency] private readonly MedievalBlockingSystem _blocking = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ChargedAttackSystem _charged = default!;
    [Dependency] private readonly AdvancedLightAttackNetwork _cueNetwork = default!;
    [Dependency] private readonly MeleeLockOnSystem _lockOn = default!;
    [Dependency] private readonly MedievalCombatAimSystem _aim = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeAllEvent<AdvancedLightAttackAimEvent>(OnAim);
        SubscribeAllEvent<AdvancedFeintInputEvent>(OnFeintInput);
        // charged inputs enter the same predicted commitment timeline.
        SubscribeAllEvent<AdvancedChargedAttackStartEvent>(OnChargedStart);
        SubscribeAllEvent<AdvancedChargedAttackReleaseEvent>(OnChargedRelease);
        if (_net.IsServer)
            SubscribeLocalEvent<AdvancedLightAttackComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<AdvancedLightAttackComponent, DroppedEvent>(OnDropped);
        SubscribeLocalEvent<AdvancedLightAttackComponent, GotUnequippedHandEvent>(OnUnequipped);
        SubscribeLocalEvent<AdvancedLightAttackComponent, EntityPausedEvent>(OnPaused);
        SubscribeLocalEvent<AdvancedLightAttackComponent, ComponentShutdown>(OnShutdown);
        InitializeDualWielding();
        InitializeBowAttacks();
        InitializeRangedWindups();
        InitializeNpcRangedAttacks();
        // attach this world to the already-registered, persistent router.
        _cueNetwork.CueReceived += OnCuePacket;
    }

    public override void Shutdown()
    {
        // reconnecting must never deliver packets to a stopped world.
        _cueNetwork.CueReceived -= OnCuePacket;
        base.Shutdown();
    }

    private void OnCuePacket(MsgAdvancedLightAttackCue message)
    {
        RaiseLocalEvent(new AdvancedLightAttackCueReceivedEvent(message));
    }

    public static TimeSpan TickDuration(float seconds, ushort tickRate, TimeSpan tickPeriod)
    {
        if (!float.IsFinite(seconds) || seconds <= 0f)
            return TimeSpan.Zero;
        return TimeSpan.FromTicks((long)MathF.Ceiling(seconds * tickRate) * tickPeriod.Ticks);
    }

    private bool? GetPresetChargeEnabled(AdvancedLightAttackComponent advanced)
        => advanced.ChargeEnabled ?? _prototypes.Index(advanced.Preset).ChargeEnabled;

    private void OnInit(EntityUid uid, AdvancedLightAttackComponent component, ComponentInit args)
    {
        if (GetPresetChargeEnabled(component) == true && !HasComp<ChargedAttackComponent>(uid))
            AddComp<ChargedAttackComponent>(uid).GrantedByPreset = true;

        // The preset owns configuration; the entity owns separate runtime state.
        // Only the server grants components, just like the preset-granted charge.
        var skills = _prototypes.Index(component.Preset).CombatSkillComponents;
        foreach (var entry in skills.Values)
        {
            var type = entry.Component.GetType();
            if (!HasComp(uid, type))
                (component.PresetGrantedSkillComponents ??= new()).Add(type);
        }
        EntityManager.AddComponents(uid, skills, removeExisting: false);
    }

    public bool TryGetChargedAttack(EntityUid weapon, [NotNullWhen(true)] out ChargedAttackComponent? charge,
        AdvancedLightAttackComponent? advanced = null)
    {
        charge = null;
        advanced ??= CompOrNull<AdvancedLightAttackComponent>(weapon);
        if (HasComp<NpcPlayerCombatComponent>(weapon) || (advanced != null && GetPresetChargeEnabled(advanced) == false))
            return false;

        if (!TryComp<ChargedAttackComponent>(weapon, out var state) ||
            (advanced == null && state.GrantedByPreset))
            return false;

        charge = state;
        return true;
    }

    public float GetChargeDamageMultiplier(AdvancedLightAttackComponent? advanced, ChargedAttackComponent charged,
        float fraction)
    {
        if (advanced != null)
        {
            var preset = _prototypes.Index(advanced.Preset);
            if ((advanced.ChargeEnabled ?? preset.ChargeEnabled) == true)
                return 1f + (preset.ChargeDamageMultiplier - 1f) * fraction;
        }

        return 1f + charged.StaticModifier * fraction;
    }

    public float GetChargeMoveSpeedMultiplier(AdvancedLightAttackComponent component, ChargedAttackComponent charged)
    {
        var multiplier = component.ChargeMoveSpeedMultiplier
            ?? _prototypes.Index(component.Preset).ChargeMoveSpeedMultiplier
            ?? charged.SpeedModifer;
        return float.IsFinite(multiplier) ? Math.Clamp(multiplier, 0f, 1f) : 1f;
    }

    /// <summary>
    /// all advanced LIGHT arc selection lives here. The melee system only
    /// exposes its existing physical/historical ArcRayCast as a small hook.
    /// Called synchronously during the strike, inside the server's history scope.
    /// </summary>
    public EntityUid? SelectLightRaycastTarget(EntityUid user, EntityUid weapon,
        MeleeWeaponComponent melee, EntityCoordinates aim, AdvancedLightAttackComponent advanced,
        out MedievalMeleeRaycastContacts? contacts, NetEntity? npcTarget = null)
    {
        contacts = null;
        var mapAim = _transform.ToMapCoordinates(aim);
        var userMap = _transform.GetMapCoordinates(user);
        if (mapAim.MapId != userMap.MapId)
            return null;

        var direction = mapAim.Position - userMap.Position;
        if (direction.LengthSquared() < 0.000001f)
            return null;

        var angle = GetAttackArc(advanced, melee, charged: false);
        contacts = _melee.LightAttackArcRaycast(userMap.Position, direction.ToWorldAngle(),
            Angle.FromDegrees(angle), GetAttackRange(advanced, melee), userMap.MapId, user, weapon);
        return SelectLightContactTarget(user, weapon, advanced.AttackId, userMap, contacts, npcTarget);
    }

    // Pure contact selection, shared by strike resolution and cosmetic observer prediction.
    public EntityUid? SelectLightContactTarget(EntityUid user, EntityUid weapon, uint attackId,
        MapCoordinates userMap, MedievalMeleeRaycastContacts contacts, NetEntity? npcTarget = null)
    {
        var hits = contacts.Targets;

        if (_lockOn.UsesNpcMeleeTargeting(user))
            return npcTarget is { } netTarget && TryGetEntity(netTarget, out var selected) &&
                hits.Contains(selected.Value) && HasComp<DamageableComponent>(selected.Value)
                ? selected : null;

        // An existing lock wins only when present in the unobstructed arc;
        // an out-of-range or blocked lock makes the attack miss, not retarget.
        if (_lockOn.GetTarget(user) is { } locked)
            return hits.Contains(locked) && HasComp<DamageableComponent>(locked) ? locked : null;

        var candidates = new List<(EntityUid Id, float Distance)>();
        var nearest = float.PositiveInfinity;
        foreach (var hit in hits)
        {
            if (hit == user || TerminatingOrDeleted(hit) || !HasComp<DamageableComponent>(hit) ||
                !_melee.TryGetLightAttackTargetPosition(user, hit, out var position))
                continue;

            var distance = Vector2.Distance(userMap.Position, position);
            nearest = MathF.Min(nearest, distance);
            candidates.Add((hit, distance));
        }

        EntityUid? first = null;
        List<EntityUid>? ties = null;
        foreach (var (id, distance) in candidates)
        {
            if (!(distance - nearest <= 0.01f))
                continue;

            if (first is not { } firstHit)
            {
                first = id;
                continue;
            }

            ties ??= new List<EntityUid> { firstHit };
            ties.Add(id);
        }

        if (ties == null)
            return first;

        // The same swing produces the same roll during prediction and replay.
        var orderedTies = ties.OrderBy(id => GetNetEntity(id).Id).ToArray();
        var seed = unchecked(((int)attackId * 397 ^ GetNetEntity(weapon).Id) * 397 ^ GetNetEntity(user).Id);
        var random = new System.Random(seed);
        return orderedTies[random.Next(orderedTies.Length)];
    }

    public float GetWindup(AdvancedLightAttackComponent component)
    {
        var windup = component.SkillAttackSettings?.WindupSeconds ??
                     component.Windup ?? _prototypes.Index(component.Preset).Windup;
        return float.IsFinite(windup) ? MathF.Max(0f, windup) : 0f;
    }

    public float GetAttackRange(AdvancedLightAttackComponent component, MeleeWeaponComponent melee)
    {
        var range = component.SkillAttackSettings?.Range ?? melee.Range;
        return float.IsFinite(range) ? MathF.Max(0f, range) : 0f;
    }

    public float GetChargeWindup(AdvancedLightAttackComponent component)
    {
        var windup = component.ChargeWindup ?? _prototypes.Index(component.Preset).ChargeWindup;
        return float.IsFinite(windup) ? MathF.Max(0f, windup) : 0.6f;
    }

    public (float Minimum, float Maximum) GetChargeTimes(AdvancedLightAttackComponent component,
        ChargedAttackComponent charge)
    {
        var minimum = GetChargeWindup(component);
        var maximum = _prototypes.Index(component.Preset).MaxChargeTime ?? charge.MaxAttackTime;
        return (minimum, float.IsFinite(maximum) ? MathF.Max(minimum, maximum) : minimum);
    }

    public float GetAttackArc(AdvancedLightAttackComponent component, MeleeWeaponComponent melee, bool charged)
    {
        var angle = component.SkillAttackSettings?.RaycastArcDegrees ?? (charged
            ? (float)GetChargedAttackArc(component, melee).Degrees
            : component.RaycastArc ?? _prototypes.Index(component.Preset).RaycastArc);
        return float.IsFinite(angle) ? Math.Clamp(angle, 0f, 360f) : 30f;
    }

    public Angle GetChargedAttackArc(AdvancedLightAttackComponent component, MeleeWeaponComponent melee)
    {
        var arc = _prototypes.Index(component.Preset).ChargedRaycastArc;
        return arc is { } degrees && float.IsFinite(degrees)
            ? Angle.FromDegrees(Math.Clamp(degrees, 0f, 360f))
            : melee.Angle;
    }

    /// <summary>Only the charge bonus changes; base health/poise damage is retained.</summary>
    public (float Damage, float Poise) GetChargeFractions(AdvancedLightAttackComponent attack,
        TimeSpan chargeEnd, TimeSpan minimum, TimeSpan maximum, bool retainFullDamageBonus = false)
    {
        var preset = _prototypes.Index(attack.Preset);
        chargeEnd = attack.FrozenChargeAt ?? chargeEnd;
        var progress = maximum <= minimum ? 1f :
            Math.Clamp((float)((chargeEnd - minimum).TotalSeconds / (maximum - minimum).TotalSeconds), 0f, 1f);
        var damage = preset.MinimumChargeDamageFraction + (1f - preset.MinimumChargeDamageFraction) * progress;
        var poise = preset.MinimumChargePoiseFraction + (1f - preset.MinimumChargePoiseFraction) * progress;
        if (attack.FeintRecommitted && !retainFullDamageBonus)
            damage *= ChargedFeintHealthBonusRetention;
        return (damage, poise);
    }

    internal float GetChargedRecoverySeconds(AdvancedLightAttackComponent attack, float attackRate)
        => _prototypes.Index(attack.Preset).ChargedRecoveryMultiplier / attackRate;

    private void OnChargedStart(AdvancedChargedAttackStartEvent message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user ||
            !_melee.TryGetWeapon(user, out var weapon, out var melee) ||
            !TryGetEntity(message.Weapon, out var requested) || requested != weapon)
            return;
        TryBeginCharged(user, weapon, melee, message.Coordinates, message.AttackId);
    }

    private void OnChargedRelease(AdvancedChargedAttackReleaseEvent message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is { } user)
            TryReleaseCharge(user, message);
    }

    public bool TryBeginCharged(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee,
        Robust.Shared.Map.NetCoordinates coordinates, uint attackId = 0)
    {
        var attack = new LightAttackEvent(null, GetNetEntity(weapon), coordinates, attackId);
        if (user != weapon || !TryComp<NpcPlayerCombatComponent>(user, out var controlled))
            return TryBegin(user, weapon, melee, attack, charged: true);

        if (_net.IsServer && !HasComp<NpcHeavyAttackComponent>(user))
            return false;

        if (controlled.HeavyStrike is not { } strike || CompOrNull<AdvancedLightAttackComponent>(weapon)?.SecondaryHeld == true)
            return false;

        return TryBegin(user, weapon, melee, attack, charged: false, npcHeavy: strike);
    }

    public bool TryReleaseCharge(EntityUid user, AdvancedChargedAttackReleaseEvent message)
    {
        if (!TryGetEntity(message.Weapon, out var weapon) ||
            !TryComp<AdvancedLightAttackComponent>(weapon, out var component))
            return false;

        var playerNpcHeavy = weapon == user && HasComp<NpcPlayerCombatComponent>(user) && component.NpcHeavyArc.HasValue;
        if (component.Attacker != user || component.AttackId != message.AttackId || (!component.IsCharged && !playerNpcHeavy))
            return false;

        if (!_melee.IsAdvancedWeaponHeldOrSelected(user, weapon.Value))
            return false;

        if (!component.SecondaryHeld)
            return true;
        component.SecondaryHeld = false;
        if (playerNpcHeavy)
        {
            // NPC heavy attacks have a fixed windup. Releasing only permits a new press.
            Dirty(weapon.Value, component);
            return true;
        }

        // Weapon selection can raise an event that replaces the component.
        var pending = component.Deleted ? IsPending(weapon.Value) : IsPending(component);
        // Once charging ends, releasing only clears the input latch.
        if (pending && !component.ParryCounterattack && !component.FrozenChargeAt.HasValue && _timing.CurTime < component.ChargeEnds)
        {
            // Release publishes its exact aim and revised strike time together.
            TryUpdateAim(user, new AdvancedLightAttackAimEvent(message.Weapon, message.AttackId, null, message.Coordinates), publish: false);
            var chargeEnd = _timing.CurTime < component.MinimumChargeEnd ? component.MinimumChargeEnd : _timing.CurTime;
            ScheduleChargedStrike(component, chargeEnd);
            Publish(weapon.Value, component);
        }
        else
            Dirty(weapon.Value, component);
        return true;
    }

    private void ScheduleChargedStrike(AdvancedLightAttackComponent component, TimeSpan chargeEnd)
    {
        component.ChargeEnds = chargeEnd;
        component.StrikeCueStarts = chargeEnd + TickDuration(InputDelay, _timing.TickRate, _timing.TickPeriod);
        component.Strikes = component.StrikeCueStarts + TickDuration(component.OriginalWindup, _timing.TickRate, _timing.TickPeriod);
    }

    private static float GetChargeStrikeWindup(AdvancedAttackPresetPrototype preset)
        => float.IsFinite(preset.ChargeStrikeWindup) ? MathF.Max(0f, preset.ChargeStrikeWindup) : 0.4f;

    public bool IsPending(EntityUid weapon)
        => TryComp<AdvancedLightAttackComponent>(weapon, out var component) && IsPending(component);

    public static bool IsPending(AdvancedLightAttackComponent component)
        => IsPending(component.Phase);

    public static bool IsPending(AdvancedLightAttackPhase phase)
        => phase is AdvancedLightAttackPhase.Preparing or AdvancedLightAttackPhase.Windup or AdvancedLightAttackPhase.FeintPaused;

    public bool HasPendingMeleeAttack(EntityUid user)
    {
        if (HasPendingMeleeAttack(user, user))
            return true;

        foreach (var held in _hands.EnumerateHeld(user))
        {
            if (HasPendingMeleeAttack(user, held))
                return true;
        }

        return _melee.TryGetWeapon(user, out var selected, out _) && HasPendingMeleeAttack(user, selected);
    }

    private bool HasPendingMeleeAttack(EntityUid user, EntityUid weapon)
    {
        if (TryComp<AdvancedLightAttackComponent>(weapon, out var attack))
            return attack.Attacker == user && IsPending(attack);

        return CompOrNull<ChargedAttackComponent>(weapon)?.CurrentAttacking == true;
    }

    public bool HasCommittedSkillAttack(EntityUid user)
    {
        foreach (var item in _hands.EnumerateHeld(user))
        {
            if (!TryComp<AdvancedLightAttackComponent>(item, out var attack))
                continue;
            if (attack.Attacker != user || !IsPending(attack))
                continue;
            if (attack.SkillAttackSettings is { SequenceStage: > 0 })
                return true;
        }
        return false;
    }

    public bool IsAttackStartLocked(EntityUid user)
    {
        if (HasCommittedSkillAttack(user))
            return true;
        if (!TryComp<AdvancedLightAttackUserComponent>(user, out var component))
            return false;
        return component.ParriedAttackStartDelayUntil > _timing.CurTime ||
               component.ParryAttackStartDelayUntil > _timing.CurTime;
    }

    public bool TryBegin(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee, LightAttackEvent attack, bool charged = false)
        => TryBegin(user, weapon, melee, attack, charged, npcHeavy: null, skillAttack: null, initialDamageMultiplier: 1f);

    private bool TryBegin(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee, LightAttackEvent attack,
        bool charged, NpcHeavyStrike? npcHeavy, AdvancedSkillAttackSettings? skillAttack = null,
        float initialDamageMultiplier = 1f, Func<bool>? commitActivation = null)
    {
        if (!TryComp<AdvancedLightAttackComponent>(weapon, out var component))
            return false;

        if (IsPending(component))
            return false;

        if (melee.NextAttack > _timing.CurTime && skillAttack?.BypassWeaponReadiness != true)
            return false;

        if (_combat.IsTargeted(user) || IsAttackStartLocked(user))
            return false;

        if (!_blocking.CanStartMeleeAttack(user))
            return false;

        ChargedAttackComponent? charge = null;
        if (charged && !TryGetChargedAttack(weapon, out charge, component))
            return false;

        if (!CanContinue(user, weapon, melee, skillAttack))
            return false;

        if (!_melee.CheckAdvancedLightAttackAttempt(user, weapon))
            return false;

        var rate = skillAttack == null ? _melee.GetAttackRate(weapon, user, melee) : 1f;
        if (!float.IsFinite(rate))
            return false;

        if (rate <= 0f)
            return false;

        if (!TryGetEntity(attack.Coordinates.NetEntity, out var coordinateEntity))
            return false;
        var coordinates = new EntityCoordinates(coordinateEntity.Value, attack.Coordinates.Position);
        if (!coordinates.IsValid(EntityManager))
            return false;
        var map = _transform.ToMapCoordinates(coordinates);
        if (map.MapId != Transform(user).MapID)
            return false;

        if (!float.IsFinite(map.Position.X) || !float.IsFinite(map.Position.Y))
            return false;

        // Repeated requests for the same weapon cannot restart a wind-up. Input
        // IDs are monotonic for a given wielder, and never choose server timing.
        if (component.Attacker == user && attack.AttackId != 0 && attack.AttackId <= component.AttackId)
            return false;

        if (commitActivation != null && !commitActivation())
            return false;

        _blocking.EndBlockForCounterattack(user);
        var id = attack.AttackId == 0 ? component.AttackId + 1 : attack.AttackId;
        if (id == 0)
            id = 1;
        component.AttackId = id;
        component.Attacker = user;
        component.PendingAttack = new LightAttackEvent(attack.Target, attack.Weapon, attack.Coordinates, id);
        component.CommittedStamina = default;
        component.FeintPauseAt = null;
        component.FeintPauseExtension = TimeSpan.Zero;
        component.FeintRecommitDamageBonus = 0f;
        component.FeintRecommitted = false;
        component.FrozenChargeAt = null;
        component.IsCharged = charged;
        component.ParryCounterattack = false;
        component.SkillAttackSettings = skillAttack?.Clone();
        component.SkillWindupOpen = skillAttack?.ModificationLeadSeconds != null;
        component.SkillAttackDamageMultiplier = skillAttack == null ? 1f : initialDamageMultiplier;
        component.NpcHeavyStrike = npcHeavy;
        component.NpcHeavyArc = npcHeavy?.ArcDegrees;
        component.SecondaryHeld = charged || npcHeavy != null && HasComp<NpcPlayerCombatComponent>(user);
        component.Phase = AdvancedLightAttackPhase.Preparing;
        component.PrimaryHeld = skillAttack == null;
        if (charged)
            component.PrimaryHeld = false;
        if (npcHeavy != null)
            component.PrimaryHeld = false;
        component.UsesPrimaryLatch = component.PrimaryHeld;
        component.Started = _timing.CurTime;
        component.CueStarts = skillAttack is { SequenceStage: > 1 }
            ? component.Started
            : component.Started + TickDuration(InputDelay, _timing.TickRate, _timing.TickPeriod);
        component.OriginalWindup = charged
            ? GetChargeStrikeWindup(_prototypes.Index(component.Preset))
            : npcHeavy?.Windup ?? GetWindup(component);
        if (charge != null)
        {
            charge.LockedPlayerTarget = _lockOn.GetChargedPlayerTarget(user);
            Dirty(weapon, charge);
            var (minimum, maximum) = GetChargeTimes(component, charge);
            component.MinimumChargeEnd = component.CueStarts + TickDuration(minimum, _timing.TickRate, _timing.TickPeriod);
            component.MaximumChargeEnd = component.CueStarts + TickDuration(maximum, _timing.TickRate, _timing.TickPeriod);
            ScheduleChargedStrike(component, component.MaximumChargeEnd);
        }
        else
        {
            component.MinimumChargeEnd = component.MaximumChargeEnd = default;
            component.ChargeEnds = component.StrikeCueStarts = default;
            component.Strikes = component.CueStarts + TickDuration(component.OriginalWindup, _timing.TickRate, _timing.TickPeriod);
        }
        component.PresentationState = AdvancedMeleeVisualState.Scheduled;
        component.Presentation = null;
        component.PresentationStrike = component.Strikes;
        RefreshDualWielding(user);
        _aim.SetGoal(user, map);
        Publish(weapon, component);
        return true;
    }

    private bool CanContinue(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee,
        AdvancedSkillAttackSettings? skillAttack = null)
    {
        if (TerminatingOrDeleted(user))
            return false;

        if (Paused(user))
            return false;

        if (Paused(weapon))
            return false;

        if (skillAttack?.RequireCombatMode != false && !_combat.IsInCombatMode(user))
            return false;

        if (!_melee.IsAdvancedWeaponHeldOrSelected(user, weapon))
            return false;

        if (!_blocker.CanAttack(user, weapon: (weapon, melee)))
            return false;

        if (TryComp<ChargedAttackComponent>(weapon, out var charge) && charge.CurrentAttacking)
        {
            if (!TryComp<AdvancedLightAttackComponent>(weapon, out var advanced))
                return false;

            if (!advanced.IsCharged)
                return false;

            if (!IsPending(advanced))
                return false;
        }

        return true;
    }

    public void ReleasePrimary(EntityUid weapon)
    {
        if (!TryComp<AdvancedLightAttackComponent>(weapon, out var component) ||
            !component.PrimaryHeld && !component.UsesPrimaryLatch)
            return;
        component.PrimaryHeld = false;
        component.UsesPrimaryLatch = false;
        Dirty(weapon, component);
    }

    private void OnAim(AdvancedLightAttackAimEvent message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is { } user)
            TryUpdateAim(user, message);
    }

    public bool TryUpdateAim(EntityUid user, AdvancedLightAttackAimEvent message)
        => TryUpdateAim(user, message, publish: true);

    private bool TryUpdateAim(EntityUid user, AdvancedLightAttackAimEvent message, bool publish)
    {
        if (!TryGetEntity(message.Weapon, out var weapon) ||
            !TryComp<AdvancedLightAttackComponent>(weapon, out var component))
            return false;

        if (component.Attacker != user || component.PendingAttack is not { } pending ||
            component.AttackId != message.AttackId || !IsPending(component))
            return false;

        if (!_melee.IsAdvancedWeaponHeldOrSelected(user, weapon.Value) ||
            !TryComp<MeleeWeaponComponent>(weapon, out var melee))
            return false;

        if (!TryGetEntity(message.Coordinates.NetEntity, out var coordinateEntity))
            return false;

        var coordinates = new EntityCoordinates(coordinateEntity.Value, message.Coordinates.Position);
        if (!coordinates.IsValid(EntityManager))
            return false;
        var map = _transform.ToMapCoordinates(coordinates);
        if (!float.IsFinite(map.Position.X) || !float.IsFinite(map.Position.Y))
            return false;

        var userTransform = Transform(user);
        if (map.MapId != userTransform.MapID)
            return false;

        var range = component.NpcHeavyStrike?.Range ?? GetAttackRange(component, melee);
        EntityUid? target = null;
        if (message.Target is { } netTarget && TryGetEntity(netTarget, out var resolved) &&
            !TerminatingOrDeleted(resolved) && resolved != weapon &&
            Vector2.DistanceSquared(map.Position, _transform.GetWorldPosition(userTransform)) <= range * range)
            target = resolved;

        _aim.SetGoal(user, map);
        var netTargetValue = _lockOn.UsesNpcMeleeTargeting(user) ? pending.Target : GetNetEntity(target);
        if (pending.Target == netTargetValue && pending.Coordinates.Equals(message.Coordinates))
            return true;

        component.PendingAttack = new LightAttackEvent(netTargetValue, message.Weapon, message.Coordinates, component.AttackId);
        if (publish)
            Publish(weapon.Value, component);
        return true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        UpdateBowAttacks();
        UpdateRangedWindups();

        var query = EntityQueryEnumerator<AdvancedLightAttackComponent, MeleeWeaponComponent>();
        while (query.MoveNext(out var weapon, out var component, out var melee))
        {
            if (component.Attacker is not { } user || _net.IsClient && _players.LocalEntity != user)
                continue;

            if (component.Phase == AdvancedLightAttackPhase.Recovery)
            {
                if (_timing.CurTime >= melee.NextAttack)
                {
                    component.Phase = AdvancedLightAttackPhase.Idle;
                    Dirty(weapon, component);
                }
                continue;
            }

            if (!IsPending(component))
                continue;
            var skillAttack = component.SkillAttackSettings;
            var canContinue = CanContinue(user, weapon, melee, skillAttack);
            if (canContinue && skillAttack?.BypassWeaponReadiness != true)
                canContinue = melee.NextAttack <= _timing.CurTime;

            var canUseNpcHeavy = HasComp<ActiveNPCComponent>(user) || HasComp<NpcPlayerCombatComponent>(user);
            if (!canContinue || (component.NpcHeavyStrike != null && !canUseNpcHeavy))
            {
                Cancel(weapon, component);
                continue;
            }

            if (component.Phase == AdvancedLightAttackPhase.Preparing && _timing.CurTime >= component.CueStarts)
            {
                var rate = skillAttack == null ? _melee.GetAttackRate(weapon, user, melee) : 1f;
                if (!float.IsFinite(rate) || rate <= 0f || !_melee.CheckAdvancedLightAttackAttempt(user, weapon))
                {
                    Cancel(weapon, component);
                    continue;
                }
                if (skillAttack == null && !component.FeintRecommitted)
                {
                    if (!TryPayInitialStamina(user, weapon, component, melee))
                    {
                        Cancel(weapon, component);
                        continue;
                    }
                }

                component.Phase = AdvancedLightAttackPhase.Windup;
                _aim.RefreshNpcWindupSpeed(user);
                if (component.IsCharged && !component.FeintRecommitted)
                    _charged.BeginAdvancedWindup(weapon, user, component.CueStarts);
                Publish(weapon, component);
            }

            // Publish the final schedule through the existing cue, not a second timeline.
            if (component.SkillWindupOpen && !CanModifySkillAttack(component, _timing.CurTime))
            {
                component.SkillWindupOpen = false;
                Publish(weapon, component);
            }

            if (AdvanceFeint(user, weapon, component))
                continue;

            if (_net.IsServer && component.Phase == AdvancedLightAttackPhase.Windup)
                PublishNpcDefenseThreat(user, weapon, melee, component);

            if (component.Phase == AdvancedLightAttackPhase.Windup && _timing.CurTime >= component.Strikes &&
                component.PendingAttack is { } attack && !IsAwaitingCounterattackParry(user, component))
                CompleteWindup(user, weapon, melee, component, attack);
        }
    }

    private void CompleteWindup(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee,
        AdvancedLightAttackComponent component, LightAttackEvent attack)
    {
        var npcHeavy = component.NpcHeavyStrike != null;
        var charged = !npcHeavy && component.IsCharged;
        ChargedAttackComponent? charge = null;
        if (charged && !TryComp(weapon, out charge))
            return;

        // The windup callbacks can replace components from the update query.
        if (component.Deleted)
        {
            if (!TryComp<AdvancedLightAttackComponent>(weapon, out var replacement) ||
                replacement.PendingAttack?.Weapon != attack.Weapon)
                return;
            if (replacement.Phase != AdvancedLightAttackPhase.Windup || _timing.CurTime < replacement.Strikes)
                return;

            component = replacement;
        }

        if (component.Attacker != user || component.AttackId != attack.AttackId)
            return;
        if ((component.IsCharged, component.NpcHeavyStrike != null) != (charged, npcHeavy))
            return;
        if (attack.Weapon != GetNetEntity(weapon))
            return;

        var strikeWeapon = melee;
        if (strikeWeapon.Deleted && !TryComp(weapon, out strikeWeapon))
            return;
        var skillAttack = component.SkillAttackSettings;
        if (skillAttack?.BypassWeaponReadiness != true && strikeWeapon.NextAttack > _timing.CurTime)
            return;

        if (!CanContinue(user, weapon, strikeWeapon, skillAttack))
            return;

        var aim = component.PendingAttack!;
        var range = component.NpcHeavyStrike?.Range ?? GetAttackRange(component, strikeWeapon);
        var coordinates = GetNetCoordinates(_aim.GetStrikeCoordinates(user, range, aim.Coordinates));
        var accepted = new LightAttackEvent(aim.Target, attack.Weapon, coordinates, component.AttackId);
        // CanContinue raises attack events. Read the presentation actor and weapon after those callbacks.
        if (component.Attacker is { } presentationUser &&
            TryComp<MeleeWeaponComponent>(weapon, out var presentationMelee))
            CaptureScheduledPresentation(presentationUser, presentationMelee, component, coordinates);
        component.PendingAttack = null;
        component.FeintPauseAt = null;
        component.SkillWindupOpen = false;
        component.Phase = AdvancedLightAttackPhase.Recovery;
        _aim.RefreshNpcWindupSpeed(user);
        if (skillAttack == null)
            component.UsesPrimaryLatch = !charged && !npcHeavy;
        Publish(weapon, component);

        var executed = false;
        try
        {
            if (npcHeavy)
            {
                if (_melee.CompleteAdvancedNpcHeavyAttack(user, weapon, melee, accepted, attack.AttackId))
                    RecordNpcSwing(user, heavy: true);
            }
            else if (charge != null)
                _melee.CompleteAdvancedChargedAttack(user, weapon, melee, accepted, charge, attack.AttackId);
            else
            {
                executed = _melee.CompleteAdvancedLightAttack(user, weapon, melee, accepted);
                if (executed)
                    RecordNpcSwing(user, heavy: false);
            }
        }
        finally
        {
            // Damage was captured by the strike before any deferred defensive confirmation.
            // A miss, rejected strike or parry cannot carry the bonus into another attack.
            var changed = false;
            if (component.FeintPauseExtension != TimeSpan.Zero || component.FeintRecommitDamageBonus != 0f)
            {
                component.FeintPauseExtension = TimeSpan.Zero;
                component.FeintRecommitDamageBonus = 0f;
                changed = true;
            }

            if (component.SkillAttackSettings != null)
            {
                component.SkillAttackSettings = null;
                component.SkillAttackDamageMultiplier = 1f;
                changed = true;
            }

            if (changed && !component.Deleted)
                Dirty(weapon, component);
        }

        // Publish after cleanup so the next stage can safely install its own profile.
        // Execution includes misses and precedes deferred defense confirmation.
        if (skillAttack is { SequenceStage: > 0 } && !TerminatingOrDeleted(user))
        {
            var result = new SkillStrikeEvent(weapon, attack.AttackId, skillAttack.SequenceStage,
                accepted.Coordinates, executed);
            RaiseLocalEvent(user, result);
        }
    }

    public void Cancel(EntityUid weapon, AdvancedLightAttackComponent component)
    {
        // Observer-side container and pause changes must not author a newer cue revision.
        if (_net.IsClient && component.Attacker != _players.LocalEntity ||
            !IsPending(component))
            return;
        component.PendingAttack = null;
        component.FeintPauseAt = null;
        component.FeintPauseExtension = TimeSpan.Zero;
        component.FeintRecommitDamageBonus = 0f;
        component.SkillAttackSettings = null;
        component.SkillWindupOpen = false;
        component.SkillAttackDamageMultiplier = 1f;
        component.PresentationState = AdvancedMeleeVisualState.Cancelled;
        component.Phase = AdvancedLightAttackPhase.Idle;
        component.NpcHeavyStrike = null;
        if (component.Attacker is { } attacker)
            _aim.RefreshNpcWindupSpeed(attacker);
        if (component.IsCharged && component.Attacker is { } user &&
            TryComp<ChargedAttackComponent>(weapon, out var charged))
        {
            if (charged.CurrentAttacking)
                _charged.StopAttacking(weapon, charged, user);
            else if (charged.LockedPlayerTarget != null)
            {
                charged.LockedPlayerTarget = null;
                Dirty(weapon, charged);
            }
        }
        // Keep the input latch and weapon recovery: cancellation is neither a
        // fresh press nor a way to clear a cooldown. Stamina is never refunded.
        Publish(weapon, component);
    }

    public void ApplyParriedAttackDelay(EntityUid user, TimeSpan until)
    {
        var wielder = EnsureComp<AdvancedLightAttackUserComponent>(user);
        if (until <= wielder.ParriedAttackStartDelayUntil)
            return;

        wielder.ParriedAttackStartDelayUntil = until;
        Dirty(user, wielder);
    }

    public void CancelPendingMeleeAttacks(EntityUid user)
    {
        // Match the actor's pending timelines in either hand, including intrinsic attacks.
        var pending = EntityQueryEnumerator<AdvancedLightAttackComponent>();
        while (pending.MoveNext(out var weapon, out var attack))
        {
            if (attack.Attacker == user)
                Cancel(weapon, attack);
        }

        foreach (var weapon in _hands.EnumerateHeld(user))
            StopCharge(weapon);

        StopCharge(user);
        if (_melee.TryGetWeapon(user, out var selected, out _) && selected != user && !_hands.IsHolding(user, selected))
            StopCharge(selected);

        void StopCharge(EntityUid weapon)
        {
            if (TryComp<ChargedAttackComponent>(weapon, out var charge) && charge.CurrentAttacking)
                _charged.StopAttacking(weapon, charge, user);
        }
    }

    public void StartParryAttackStartDelay(EntityUid user, TimeSpan until)
    {
        var wielder = EnsureComp<AdvancedLightAttackUserComponent>(user);
        if (until <= wielder.ParryAttackStartDelayUntil)
            return;

        wielder.ParryAttackStartDelayUntil = until;
        Dirty(user, wielder);
    }

    public void EndParryAttackStartDelay(EntityUid user)
    {
        if (!TryComp<AdvancedLightAttackUserComponent>(user, out var component))
            return;
        component.ParryAttackStartDelayUntil = TimeSpan.Zero;
        Dirty(user, component);
    }

    private void Publish(EntityUid weapon, AdvancedLightAttackComponent component, EntityUid? opponent = null,
        bool includeOwner = false)
    {
        UpdateScheduledPresentation(weapon, component);
        component.Revision++;
        if (_net.IsServer)
        {
            component.ServerRealSample = _timing.RealTime;
            component.ServerSimulationSample = _timing.CurTime;
        }
        Dirty(weapon, component);
        if (!_net.IsServer || component.Attacker is not { } user || TerminatingOrDeleted(user))
            return;

        var message = new MsgAdvancedLightAttackCue
        {
            Weapon = GetNetEntity(weapon),
            Attacker = GetNetEntity(user),
            AttackId = component.AttackId,
            Revision = component.Revision,
            Phase = component.Phase,
            Started = component.Started,
            CueStarts = component.CueStarts,
            Strikes = component.Strikes,
            ChargeEnds = component.ChargeEnds,
            MaximumChargeEnd = component.MaximumChargeEnd,
            StrikeCueStarts = component.StrikeCueStarts,
            ServerRealSample = component.ServerRealSample,
            ServerSimulationSample = component.ServerSimulationSample,
            IsCharged = component.IsCharged,
            ParryCounterattack = component.ParryCounterattack,
            FeintPauseAt = component.FeintPauseAt,
            NpcHeavyArc = component.NpcHeavyArc,
            SkillAttackArc = component.SkillAttackSettings?.RaycastArcDegrees,
            SkillWindupOpen = component.SkillWindupOpen,
            PresentationState = component.PresentationState,
            PresentationStrike = component.PresentationStrike,
            Presentation = component.Presentation,
        };
        var recipients = Filter.PvsExcept(user);
        if ((includeOwner || component.ParryCounterattack ||
            component.PresentationState == AdvancedMeleeVisualState.Confirmed && UsesServerSwingCue(user, component)) &&
            _players.TryGetSessionByEntity(user, out var owner))
            recipients.AddPlayer(owner);
        if (opponent is { } target && target != user && _players.TryGetSessionByEntity(target, out var session))
            recipients.AddPlayer(session);

        foreach (var recipient in recipients.Recipients)
            _net.ServerSendMessage(message, recipient.Channel);
    }

    private void OnDropped(EntityUid uid, AdvancedLightAttackComponent component, DroppedEvent args)
    {
        Cancel(uid, component);
    }

    private void OnUnequipped(EntityUid uid, AdvancedLightAttackComponent component, GotUnequippedHandEvent args)
    {
        Cancel(uid, component);
        ReleasePrimary(uid);
    }

    private void OnPaused(EntityUid uid, AdvancedLightAttackComponent component, ref EntityPausedEvent args)
        => Cancel(uid, component);

    private void OnShutdown(EntityUid uid, AdvancedLightAttackComponent component, ComponentShutdown args)
    {
        Cancel(uid, component);
        if (!_net.IsServer || TerminatingOrDeleted(uid))
            return;

        if (TryComp<ChargedAttackComponent>(uid, out var charge) && charge.GrantedByPreset)
            RemComp(uid, charge);

        if (component.PresetGrantedSkillComponents is { } granted)
        {
            foreach (var type in granted)
                RemComp(uid, type);
            component.PresetGrantedSkillComponents = null;
        }
    }
}
