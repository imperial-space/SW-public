using System.Linq;
using System.Numerics;
using Content.Shared.Clothing;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Imperial.Medieval.SkeletonInvasion;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.SkeletonInvasion;

public sealed partial class SkeletonProgressionSystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedStaminaSystem _stamina = default!;
    [Dependency] private readonly ThrowingSystem _throwing = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;

    private void InitializeGifts()
    {
        InitializeParts();
        InitializeTransfer();
        SubscribeLocalEvent<MorbiusGiftsComponent, MorbiusGiftEvent>(OnGift);
        SubscribeLocalEvent<MorbiusGiftsComponent, MorbiusPlaceGiftEvent>(OnPlaceGift);
        SubscribeLocalEvent<MorbiusGiftsComponent, ProjectileReflectAttemptEvent>(OnProjectile);
        SubscribeLocalEvent<MorbiusFieldComponent, MapInitEvent>(OnFieldInit, after: [typeof(LoadoutSystem)]);
    }

    private void RefreshPowers(Entity<SkeletonProgressionComponent> ent)
    {
        if (!TryComp<MorbiusGiftsComponent>(ent, out var gifts))
            return;

        foreach (var (id, action) in gifts.Actions.ToArray())
        {
            if (ent.Comp.Upgrades.Contains(id))
                continue;

            gifts.Actions.Remove(id);
            _actions.RemoveAction(ent.Owner, action);
        }

        foreach (var id in ent.Comp.Upgrades)
        {
            if (gifts.Actions.ContainsKey(id) || _prototypes.Index(id).Action is not { } prototype)
                continue;

            if (_actions.AddAction(ent.Owner, prototype.Id) is { } action)
                gifts.Actions.Add(id, action);
        }
    }

    private void OnGift(Entity<MorbiusGiftsComponent> ent, ref MorbiusGiftEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || !IsAntagonist(ent.Owner) || !_mobState.IsAlive(ent.Owner))
            return;

        var gifts = ent.Comp;
        var action = args.Action.Owner;
        if (gifts.Actions.GetValueOrDefault("Pallbearer") == action)
        {
            ChooseRecipient(ent.Owner, gifts);
            return;
        }

        if (gifts.Actions.GetValueOrDefault("AshSeal") == action)
        {
            args.Handled = SealPart(ent.Owner, gifts);
            return;
        }

        if (gifts.Actions.GetValueOrDefault("FuneralMarch") == action)
        {
            gifts.MarchEnd = _timing.CurTime + gifts.MarchDuration;
            gifts.LastTrail = null;
        }
        else if (gifts.Actions.GetValueOrDefault("BoneScreen") == action)
        {
            gifts.Armor = Spawn("MorbiusArmorVisual", new EntityCoordinates(ent.Owner, Vector2.Zero));
            gifts.Charges = gifts.ArmorCharges;
        }
        else if (gifts.Actions.GetValueOrDefault("BlackVesper") == action)
        {
            Spawn("MorbiusWaveVisual", new EntityCoordinates(ent.Owner, Vector2.Zero));
            gifts.WaveAt = _timing.CurTime + gifts.WaveDelay;
        }
        else
            return;

        args.Handled = true;
    }

    private void OnPlaceGift(Entity<MorbiusGiftsComponent> ent, ref MorbiusPlaceGiftEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || !IsAntagonist(ent.Owner) || !_mobState.IsAlive(ent.Owner))
            return;

        var gifts = ent.Comp;
        var action = args.Action.Owner;
        var target = _transform.ToMapCoordinates(args.Target);
        var position = _transform.ToCoordinates(target);
        if (gifts.Actions.GetValueOrDefault("FalseTrail") == action)
        {
            var direction = target.Position - _transform.GetWorldPosition(ent.Owner);
            if (direction.LengthSquared() < 0.001f || !CarriesNeededPart(ent.Owner))
                return;

            var decoy = Spawn("MorbiusDecoy", Transform(ent.Owner).Coordinates);
            Comp<MorbiusFieldComponent>(decoy).Direction = Vector2.Normalize(direction);
            gifts.HadFootsteps = TryComp<FootstepModifierComponent>(ent, out var original);
            gifts.Footsteps = original?.FootstepSoundCollection;
            var footsteps = EnsureComp<FootstepModifierComponent>(ent);
            footsteps.FootstepSoundCollection = null;
            Dirty(ent.Owner, footsteps);
            gifts.SilentUntil = _timing.CurTime + gifts.SilenceDuration;
        }
        else if (gifts.Actions.GetValueOrDefault("RibBell") == action)
        {
            if (gifts.Rune is { } old && Exists(old))
                QueueDel(old);
            gifts.Rune = Spawn("MorbiusRibBell", position);
        }
        else if (gifts.Actions.GetValueOrDefault("GraveGrip") == action)
            Spawn("MorbiusGraveGrip", position);
        else if (gifts.Actions.GetValueOrDefault("Ossuary") == action)
            Spawn("MorbiusOssuary", position);
        else if (gifts.Actions.GetValueOrDefault("HollowPsalm") == action)
            Spawn("MorbiusHollowPsalm", position);
        else
            return;

        args.Handled = true;
    }

    private void OnProjectile(Entity<MorbiusGiftsComponent> ent, ref ProjectileReflectAttemptEvent args)
    {
        if (args.Cancelled || args.Component.ProjectileSpent || ent.Comp.Charges <= 0 ||
            !Exists(ent.Comp.Armor) || !HasComp<GunComponent>(args.Component.Weapon))
            return;

        args.Cancelled = true;
        args.Component.ProjectileSpent = true;
        QueueDel(args.ProjUid);
        if (--ent.Comp.Charges == 0)
            QueueDel(ent.Comp.Armor);
    }

    private void UpdateGifts()
    {
        UpdateGear();
        UpdateFields();
        UpdateStrides();
        var now = _timing.CurTime;
        var followers = EntityQueryEnumerator<MorbiusGiftsComponent, SkeletonProgressionComponent>();
        while (followers.MoveNext(out var uid, out var gifts, out var progression))
        {
            if (gifts.SilentUntil != TimeSpan.Zero && gifts.SilentUntil <= now)
            {
                gifts.SilentUntil = TimeSpan.Zero;
                if (gifts.HadFootsteps && TryComp<FootstepModifierComponent>(uid, out var footsteps))
                {
                    footsteps.FootstepSoundCollection = gifts.Footsteps;
                    Dirty(uid, footsteps);
                }
                else
                    RemComp<FootstepModifierComponent>(uid);
            }

            if (gifts.WaveAt != TimeSpan.Zero && gifts.WaveAt <= now)
            {
                gifts.WaveAt = TimeSpan.Zero;
                if (progression.Upgrades.Contains("BlackVesper"))
                    Wave(uid, gifts);
            }

            if (gifts.MarchEnd > now && progression.Upgrades.Contains("FuneralMarch"))
            {
                var current = _transform.GetMapCoordinates(uid);
                if (gifts.LastTrail is not { } last || !current.InRange(last, gifts.TrailSpacing))
                {
                    Spawn("MorbiusTrail", Transform(uid).Coordinates);
                    gifts.LastTrail = current;
                }
            }

            UpdateCompass(uid, gifts, progression);
        }
    }

    private void Wave(EntityUid owner, MorbiusGiftsComponent gifts)
    {
        var center = _transform.GetMapCoordinates(owner);
        var damage = new DamageSpecifier();
        damage.DamageDict["Blunt"] = gifts.WaveDamage;
        foreach (var target in _lookup.GetEntitiesInRange<MobStateComponent>(Transform(owner).Coordinates,
                     gifts.WaveRadius, LookupFlags.Uncontained))
        {
            var position = _transform.GetMapCoordinates(target.Owner);
            if (target.Owner == owner || !center.InRange(position, gifts.WaveRadius))
                continue;

            _damage.TryChangeDamage(target.Owner, damage, origin: owner);
            if (TerminatingOrDeleted(target.Owner))
                continue;

            _stamina.TakeStaminaDamage(target.Owner, gifts.WaveStamina);
            var delta = position.Position - center.Position;
            var direction = delta.LengthSquared() > 0.001f ? Vector2.Normalize(delta) : Vector2.UnitX;
            _throwing.TryThrow(target.Owner, direction * gifts.WaveDistance, gifts.WaveSpeed, owner,
                pushbackRatio: 0f, recoil: false);
        }
    }
}
