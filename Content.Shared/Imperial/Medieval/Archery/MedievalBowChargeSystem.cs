
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.CombatMode;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Timing;
using Content.Shared.Damage.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using System.Numerics;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio.Systems;
using Content.Shared.Wieldable.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;

namespace Content.Shared.Imperial.Medieval.Archery;

public sealed class MedievalBowChargeSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedHandsSystem _handsSystem = default!;
    [Dependency] private readonly SharedCombatModeSystem _combatMode = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedStaminaSystem _staminaSystem = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _modifierSystem = default!;
    [Dependency] private readonly SharedTransformSystem _transformSystem = default!;
    [Dependency] private readonly SharedGunSystem _gunSystem = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private readonly SharedAudioSystem _audioSystem = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalBowChargeComponent, ComponentInit>(OnChargeInit);
        SubscribeLocalEvent<MedievalBowChargeComponent, ShotAttemptedEvent>(OnShotAttempted);
        SubscribeLocalEvent<MedievalBowChargeComponent, ComponentShutdown>(OnShutdown);
        SubscribeAllEvent<MedievalBowChargeStart>(OnStart);
        SubscribeAllEvent<MedievalBowChargeCancel>(OnCancel);
        SubscribeLocalEvent<MedievalBowChargeComponent, AttemptMeleeEvent>(OnMeleeAttempt);
        SubscribeLocalEvent<MedievalBowChargeComponent, MeleeHitEvent>(OnMeleeHit);
    }

    private void OnChargeInit(Entity<MedievalBowChargeComponent> bow, ref ComponentInit args)
    {
        const float minInterval = 0.25f;
        const float maxInterval = 1f;

        var interval = bow.Comp.StaminaDrainInterval;
        bow.Comp.StaminaDrainInterval = interval >= minInterval ? Math.Min(interval, maxInterval) : minInterval;
    }

    private void OnMeleeAttempt(EntityUid bow, MedievalBowChargeComponent charge, ref AttemptMeleeEvent args)
    {
        if (charge.IsCharging)
            args.Cancelled = true;
    }

    private void OnMeleeHit(EntityUid bow, MedievalBowChargeComponent charge, MeleeHitEvent args)
    {
        if (!_net.IsServer || !args.IsHit || args.HitEntities.Count == 0 || args.Direction != null)
            return;

        if (charge.Crossbow || charge.IsCharging || charge.MeleeKnockback <= 0f)
            return;

        var userTransform = Transform(args.User);
        var userPosition = _transformSystem.GetWorldPosition(userTransform);
        var userMap = userTransform.MapID;

        foreach (var target in args.HitEntities)
        {
            if (target == args.User)
                continue;

            var targetTransform = Transform(target);
            if (targetTransform.MapID != userMap ||
                !TryComp<PhysicsComponent>(target, out var physics) || physics.BodyType == BodyType.Static)
                continue;

            var targetPosition = _transformSystem.GetWorldPosition(targetTransform);
            var direction = targetPosition - userPosition;

            if (direction.LengthSquared() <= 0.0001f)
                continue;

            var impulse = Vector2.Normalize(direction)
                * charge.MeleeKnockback
                * physics.Mass;

            _physicsSystem.ApplyLinearImpulse(target, impulse, body: physics);
        }
    }

    private void OnStart(MedievalBowChargeStart msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user)
            return;

        var bow = GetEntity(msg.Bow);

        TryStartCharging(user, bow);
    }

    private void OnCancel(MedievalBowChargeCancel msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user)
            return;

        var bow = GetEntity(msg.Bow);

        if (!TryComp<MedievalBowChargeComponent>(bow, out var charge) ||
            charge.ChargingUser != user || !charge.IsCharging)
            return;

        CancelCharging(bow, charge);
    }

    internal bool HasAmmo(EntityUid bow)
    {
        var ammoEvent = new GetAmmoCountEvent();
        RaiseLocalEvent(bow, ref ammoEvent);

        return ammoEvent.Count > 0;
    }

    private bool IsWieldingBow(EntityUid user, EntityUid bow) =>
        _handsSystem.GetActiveItem(user) == bow && CompOrNull<WieldableComponent>(bow) is { Wielded: true };

    internal bool CanKeepDrawing(EntityUid user, EntityUid bow) =>
        IsWieldingBow(user, bow) && _combatMode.IsInStandardCombat(user) && !_mobState.IsIncapacitated(user);

    internal bool CanUseCrossbow(EntityUid user, EntityUid bow)
    {
        if (_handsSystem.GetActiveItem(user) != bow ||
            !_combatMode.IsInStandardCombat(user) || _mobState.IsIncapacitated(user))
            return false;

        return !HasComp<GunRequiresWieldComponent>(bow) || CompOrNull<WieldableComponent>(bow) is { Wielded: true };
    }

    internal EntityUid? GetNockedArrow(EntityUid bow) =>
        _containers.TryGetContainer(bow, "projectiles", out var slot) && slot.ContainedEntities.Count > 0
            ? slot.ContainedEntities[0]
            : null;

    private bool IsMeleeBusy(EntityUid bow) => TryComp<MeleeWeaponComponent>(bow, out var melee) &&
        (melee.NextAttack > _timing.CurTime || melee.Attacking);

    public bool TryStartCharging(EntityUid user, EntityUid bow)
    {
        if (CompOrNull<MedievalBowChargeComponent>(bow) is not { Crossbow: false, IsCharging: false } charge)
            return false;

        if (IsMeleeBusy(bow))
            return false;

        if (!CanKeepDrawing(user, bow) || !HasAmmo(bow))
            return false;

        charge.IsCharging = true;
        charge.ChargingUser = user;

        charge.ChargeStartTime = _timing.CurTime;
        charge.NextStaminaDrainTime = _timing.CurTime + TimeSpan.FromSeconds(charge.StaminaDrainInterval);

        _audioSystem.PlayPredicted(charge.DrawSound, bow, user);

        DirtyFields(bow, charge, null, nameof(charge.IsCharging), nameof(charge.ChargingUser),
            nameof(charge.ChargeStartTime), nameof(charge.NextStaminaDrainTime));
        _modifierSystem.RefreshMovementSpeedModifiers(user);
        return true;
    }

    private void OnShotAttempted(EntityUid bow, MedievalBowChargeComponent charge, ref ShotAttemptedEvent args)
    {
        if (!charge.AllowShot)
            args.Cancel();
    }

    private void OnShutdown(EntityUid bow, MedievalBowChargeComponent charge, ComponentShutdown args)
        => CancelCharging(bow, charge, dirty: false);

    public void CancelCharging(EntityUid bow)
    {
        if (TryComp<MedievalBowChargeComponent>(bow, out var charge))
            CancelCharging(bow, charge);
    }

    internal void CancelCharging(EntityUid bow, MedievalBowChargeComponent charge, bool dirty = true)
    {
        if (!charge.IsCharging)
            return;

        var user = charge.ChargingUser;
        var cancelledShot = charge.AllowShot ? null : charge.QueuedShot;
        charge.IsCharging = false;
        charge.ChargingUser = null;
        charge.ChargeStartTime = TimeSpan.Zero;
        charge.NextStaminaDrainTime = TimeSpan.Zero;
        charge.AllowShot = false;
        charge.QueuedShot = null;
        charge.CorrectedAim = null;
        charge.AimHistory?.Clear();

        if (dirty)
        {
            DirtyFields(bow, charge, null, nameof(charge.IsCharging), nameof(charge.ChargingUser),
                nameof(charge.ChargeStartTime), nameof(charge.NextStaminaDrainTime), nameof(charge.QueuedShot));
        }

        if (user is not { } uid || !Exists(uid))
            return;

        if (cancelledShot is { } shot)
            _gunSystem.RejectProjectilePrediction(uid, GetNetEntity(bow), shot.InputTick);
        _modifierSystem.RefreshMovementSpeedModifiers(uid);
    }

    // pure calculation for server damage and client presentation.
    public static DamageSpecifier CalculateArrowHealthDamage(
        MedievalBowChargeComponent bow, PoiseArcheryComponent arrow, float chargeMultiplier)
    {
        var damage = new DamageSpecifier();
        AddDamage(arrow.DamageType,
            arrow.FixedDamage + bow.BaseBowDamage * chargeMultiplier * arrow.DamageMultiplier);
        AddDamage("Blunt", bow.BaseBluntImpact * chargeMultiplier * arrow.BluntMultiplier);
        if (arrow.SecondaryDamageType is { } secondaryType)
        {
            AddDamage(secondaryType, arrow.SecondaryFixedDamage +
                bow.BaseBowDamage * chargeMultiplier * arrow.SecondaryDamageMultiplier);
        }
        return damage;

        void AddDamage(string type, float amount)
        {
            if (amount <= 0f)
                return;
            damage.DamageDict.TryGetValue(type, out var existing);
            damage.DamageDict[type] = existing + FixedPoint2.New(amount);
        }
    }

    public float GetChargeMultiplier(EntityUid bow) =>
        TryComp<MedievalBowChargeComponent>(bow, out var charge) && charge.IsCharging
            ? charge.QueuedShot?.ChargeMultiplier ?? GetChargeMultiplier(charge)
            : 0f;

    internal float GetChargeMultiplier(MedievalBowChargeComponent charge)
    {
        var elapsed = (float)(_timing.CurTime - charge.ChargeStartTime).TotalSeconds;

        if (elapsed < charge.MinChargeTime)
            return 0f;

        if (charge.MaxChargeTime <= charge.MinChargeTime)
            return charge.MaxChargeMultiplier;

        var progress = Math.Clamp((elapsed - charge.MinChargeTime) / (charge.MaxChargeTime - charge.MinChargeTime), 0f, 1f);

        return charge.MinChargeMultiplier + (charge.MaxChargeMultiplier - charge.MinChargeMultiplier) * progress;
    }

    internal void UpdateDraw(EntityUid bow, EntityUid user, MedievalBowChargeComponent charge)
    {
        if (!IsWieldingBow(user, bow) || !_combatMode.IsInStandardCombat(user))
        {
            CancelCharging(bow, charge);
            return;
        }

        if (!HasAmmo(bow) || _mobState.IsIncapacitated(user))
        {
            // The ammo query can dispatch events that change the charge component.
            CancelCharging(bow);
            return;
        }

        if (_timing.CurTime < charge.NextStaminaDrainTime)
            return;

        var drainInterval = TimeSpan.FromSeconds(charge.StaminaDrainInterval);
        var overdue = _timing.CurTime - charge.NextStaminaDrainTime;
        var drainTicks = 1 + overdue.Ticks / drainInterval.Ticks;
        var staminaCost = charge.StaminaDrainPerSecond * charge.StaminaDrainInterval * drainTicks;

        if (!_staminaSystem.TryTakeStamina(user, staminaCost, ignoreResist: true, log: false))
        {
            CancelCharging(bow);
            return;
        }

        charge.NextStaminaDrainTime += TimeSpan.FromTicks(drainInterval.Ticks * drainTicks);
        DirtyField(bow, charge, nameof(charge.NextStaminaDrainTime));
    }
}
