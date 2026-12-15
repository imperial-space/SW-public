using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server.Destructible;
using Content.Server.Imperial.Medieval.EventShop;
using Content.Server.Polymorph.Components;
using Content.Server.Popups;
using Content.Server.Weapons.Melee;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Destructible;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Calendar;
using Content.Shared.Imperial.Medieval.EventShop;
using Content.Shared.Imperial.Medieval.Lycantropy;
using Content.Shared.Imperial.Medieval.MonsterHunter;
using Content.Shared.Imperial.Medieval.Trading;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Maps;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Polymorph;
using Content.Shared.Traits.Assorted;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Lycantropy;

public sealed class LycantropyHunterSystem : EntitySystem
{
    private static readonly ProtoId<DamageTypePrototype> PiercingDamageType = "Piercing";

    [Dependency] private readonly EventShopSystem _eventShop = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly LycantropySystem _lycantropy = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly MeleeWeaponSystem _melee = default!;
    [Dependency] private readonly MetaDataSystem _metadata = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly MobThresholdSystem _mobThreshold = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    private readonly HashSet<string> _executionRewardedCharacters = new();
    private readonly HashSet<string> _kissRewardedCharacters = new();
    private readonly HashSet<string> _infectionRewardedCharacters = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundCleanup);
        SubscribeLocalEvent<LycantropyInfectionAttemptEvent>(OnInfectionAttempt);
        SubscribeLocalEvent<LycantropyHunterShopPlacerComponent, AfterInteractEvent>(OnPlacerAfterInteract);

        SubscribeLocalEvent<LycantropyHunterShopComponent, InteractUsingEvent>(OnHunterShopInteractUsing);
        SubscribeLocalEvent<LycantropyHunterShopComponent, BeforeDamageChangedEvent>(OnHunterShopBeforeDamageChanged);
        SubscribeLocalEvent<LycantropyHunterShopComponent, DestructionEventArgs>(OnHunterShopDestroyed);
        SubscribeLocalEvent<LycantropyHunterShopComponent, ExaminedEvent>(OnHunterShopExamined);
        SubscribeLocalEvent<LycantropyHunterShopComponent, GetVerbsEvent<AlternativeVerb>>(OnHunterShopGetVerbs);

        SubscribeLocalEvent<LycantropyHunterShopRuinedComponent, DamageChangedEvent>(
            OnRuinedShopDamageChanged,
            before: [typeof(DestructibleSystem)]);
        SubscribeLocalEvent<LycantropyHunterShopRuinedComponent, ExaminedEvent>(OnRuinedShopExamined);

        SubscribeLocalEvent<LycantropyCrossHuntComponent, AfterInteractEvent>(OnCrossAfterInteract);
        SubscribeLocalEvent<LycantropyCrossHuntComponent, LycantropyCrossExecuteDoAfterEvent>(OnCrossExecuteDoAfter);
        SubscribeLocalEvent<LycantropyCrossHuntComponent, UseInHandEvent>(OnCrossUseInHand);
        SubscribeLocalEvent<LycantropyCrossHuntComponent, GetVerbsEvent<AlternativeVerb>>(OnCrossGetVerbs);
        SubscribeLocalEvent<LycantropyCrossHuntComponent, ExaminedEvent>(OnCrossExamined);
        SubscribeLocalEvent<LycantropyHunterReinforcementComponent, UseInHandEvent>(OnReinforcementUseInHand);
    }

    private void OnRoundCleanup(RoundRestartCleanupEvent args)
    {
        _executionRewardedCharacters.Clear();
        _kissRewardedCharacters.Clear();
        _infectionRewardedCharacters.Clear();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        var query = EntityQueryEnumerator<LycantropyHunterShopComponent, DamageableComponent>();
        while (query.MoveNext(out var uid, out var shop, out var damageable))
        {
            if (TerminatingOrDeleted(uid) || curTime < shop.NextRegenTime)
                continue;

            shop.NextRegenTime = curTime + TimeSpan.FromSeconds(1);

            if (shop.RegenPerSecond > 0f && damageable.TotalDamage > FixedPoint2.Zero)
                _lycantropy.HealTotalDamage(uid, FixedPoint2.New(shop.RegenPerSecond), damageable);
        }
    }

    private void OnPlacerAfterInteract(EntityUid uid, LycantropyHunterShopPlacerComponent comp, AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach)
            return;

        if (!HasComp<MonsterHunterComponent>(args.User))
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-hunter-only"), args.User, args.User);
            args.Handled = true;
            return;
        }

        var gridUid = _transform.GetGrid(args.ClickLocation);
        if (gridUid is not { } validGrid ||
            !TryComp<MapGridComponent>(validGrid, out var grid) ||
            !_maps.TryGetTileRef(validGrid, grid, args.ClickLocation, out var tileRef) ||
            tileRef.Tile.IsEmpty)
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-invalid-tile"), args.User, args.User);
            args.Handled = true;
            return;
        }

        var spawnCoords = _maps.GridTileToLocal(validGrid, grid, tileRef.GridIndices);
        const CollisionGroup blockingMask = CollisionGroup.Impassable |
                                            CollisionGroup.MidImpassable |
                                            CollisionGroup.LowImpassable |
                                            CollisionGroup.MachineMask;
        if (_turf.IsTileBlocked(tileRef, blockingMask))
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-blocked"), args.User, args.User);
            args.Handled = true;
            return;
        }

        foreach (var _ in _lookup.GetEntitiesInRange<TradingComponent>(spawnCoords, comp.CheckRadius))
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-blocked"), args.User, args.User);
            args.Handled = true;
            return;
        }

        foreach (var _ in _lookup.GetEntitiesInRange<EventShopComponent>(spawnCoords, comp.CheckRadius))
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-blocked"), args.User, args.User);
            args.Handled = true;
            return;
        }

        foreach (var _ in _lookup.GetEntitiesInRange<LycantropyDirewolfLairComponent>(spawnCoords, comp.CheckRadius))
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-blocked"), args.User, args.User);
            args.Handled = true;
            return;
        }

        var shopUid = Spawn(comp.ShopPrototype, spawnCoords);
        if (TryComp<EventShopComponent>(shopUid, out var shop))
        {
            _eventShop.BindOwner(shopUid, shop, args.User);
            if (comp.HasSavedBalance)
            {
                shop.Balance = comp.SavedBalance;
            }

            _metadata.SetEntityName(shopUid, Loc.GetString("ent-MedievalHunterShopHole"));
        }

        _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-placed"), shopUid, args.User);
        QueueDel(uid);
        args.Handled = true;
    }

    private void OnHunterShopInteractUsing(
        EntityUid uid,
        LycantropyHunterShopComponent comp,
        InteractUsingEvent args)
    {
        if (args.Handled ||
            !TryComp<EventShopComponent>(uid, out var shop) ||
            !TryComp<LycantropyCrossHuntComponent>(args.Used, out var cross))
        {
            return;
        }

        args.Handled = true;
        if (!HasComp<MonsterHunterComponent>(args.User) ||
            (shop.AccountOwner != null && !_eventShop.IsOwner(args.User, shop)))
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-access-denied"), uid, args.User);
            return;
        }

        if (cross.StoredPoints <= 0)
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-cross-empty"), uid, args.User);
            return;
        }

        var gained = cross.StoredPoints;
        _eventShop.AddBalance(uid, shop, gained);
        _popup.PopupEntity(
            Loc.GetString("popup-lycantropy-hunter-cross-turned-in", ("points", gained), ("balance", shop.Balance)),
            uid,
            args.User);
        QueueDel(args.Used);
    }

    private void OnHunterShopBeforeDamageChanged(
        EntityUid uid,
        LycantropyHunterShopComponent comp,
        ref BeforeDamageChangedEvent args)
    {
        if (comp.MaxDamagePerHit <= 0f)
            return;

        var total = args.Damage.GetTotal();
        if (total <= FixedPoint2.Zero || total.Float() <= comp.MaxDamagePerHit)
            return;

        var factor = comp.MaxDamagePerHit / total.Float();
        foreach (var key in args.Damage.DamageDict.Keys.ToList())
        {
            var val = args.Damage.DamageDict[key];
            if (val > FixedPoint2.Zero)
                args.Damage.DamageDict[key] = FixedPoint2.New(MathF.Max(0.01f, val.Float() * factor));
        }
    }

    private void OnHunterShopDestroyed(
        EntityUid uid,
        LycantropyHunterShopComponent comp,
        DestructionEventArgs args)
    {
        Spawn(comp.RuinedPrototype, Transform(uid).Coordinates);
    }

    private void OnRuinedShopDamageChanged(
        EntityUid uid,
        LycantropyHunterShopRuinedComponent comp,
        DamageChangedEvent args)
    {
        if (comp.TransformedToLair || TerminatingOrDeleted(uid) || !args.DamageIncreased)
            return;

        if (args.Origin is not { } origin || TerminatingOrDeleted(origin) || !IsLycanAttacker(origin))
            return;

        comp.TransformedToLair = true;
        Spawn(comp.DirewolfLairPrototype, Transform(uid).Coordinates);
        QueueDel(uid);
    }

    private void OnHunterShopExamined(
        EntityUid uid,
        LycantropyHunterShopComponent comp,
        ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !TryComp<DamageableComponent>(uid, out var damageable))
            return;

        PushHealthExamine(args, damageable, comp.MaxHealth);
    }

    private void OnRuinedShopExamined(
        EntityUid uid,
        LycantropyHunterShopRuinedComponent comp,
        ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !TryComp<DamageableComponent>(uid, out var damageable))
            return;

        PushHealthExamine(args, damageable, comp.MaxHealth);
        args.PushMarkup(Loc.GetString("examine-lycantropy-hunter-shop-ruined-hint"));
    }

    private void PushHealthExamine(ExaminedEvent args, DamageableComponent damageable, float maxHealth)
    {
        var maxHp = Math.Max(1, (int) MathF.Round(maxHealth));
        var currentHp = Math.Clamp((int) MathF.Ceiling(maxHp - damageable.TotalDamage.Float()), 0, maxHp);
        var ratio = currentHp / (float) maxHp;
        var color = ratio >= 0.75f ? "green" : ratio >= 0.4f ? "yellow" : "red";
        args.PushMarkup(Loc.GetString(
            "examine-lycantropy-hunter-shop-hp",
            ("current", currentHp),
            ("max", maxHp),
            ("color", color)));
    }

    private void OnHunterShopGetVerbs(
        EntityUid uid,
        LycantropyHunterShopComponent comp,
        GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !HasComp<MonsterHunterComponent>(args.User))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("verb-lycantropy-hunter-shop-move"),
            Act = () => TryPickupHunterShop(uid, comp, args.User),
        });
    }

    private void TryPickupHunterShop(EntityUid uid, LycantropyHunterShopComponent comp, EntityUid user)
    {
        if (!TryComp<MonsterHunterComponent>(user, out var hunter))
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-access-denied"), uid, user);
            return;
        }

        if (TryComp<EventShopComponent>(uid, out var shop) &&
            shop.AccountOwner != null &&
            !_eventShop.IsOwner(user, shop))
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-access-denied"), uid, user);
            return;
        }

        if (TryComp<DamageableComponent>(uid, out var damageable) && damageable.TotalDamage > FixedPoint2.Zero)
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-need-full-hp"), uid, user);
            return;
        }

        var curTime = _timing.CurTime;
        if (curTime < hunter.NextShopMoveTime)
        {
            var minutesLeft = Math.Max(1, (int) Math.Ceiling((hunter.NextShopMoveTime - curTime).TotalMinutes));
            _popup.PopupEntity(
                Loc.GetString("popup-lycantropy-hunter-shop-move-cooldown", ("minutes", minutesLeft)),
                uid,
                user);
            return;
        }

        hunter.NextShopMoveTime = curTime + hunter.ShopMoveCooldown;
        _eventShop.CloseUi(uid);

        var placer = Spawn(comp.PlacerPrototype, Transform(uid).Coordinates);
        if (TryComp<LycantropyHunterShopPlacerComponent>(placer, out var placerComp) && shop != null)
        {
            placerComp.HasSavedBalance = true;
            placerComp.SavedBalance = shop.Balance;
        }

        _hands.PickupOrDrop(user, placer);
        _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-packed"), user, user);
        QueueDel(uid);
    }

    private void OnCrossAfterInteract(EntityUid uid, LycantropyCrossHuntComponent comp, AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target || target == args.User)
            return;

        if (!HasComp<MonsterHunterComponent>(args.User))
            return;

        if (!(_mobState.IsCritical(target) || _mobState.IsDead(target)) || !IsLycanVictim(target))
            return;

        args.Handled = true;

        var doAfterArgs = new DoAfterArgs(
            EntityManager,
            args.User,
            comp.ExecuteDuration,
            new LycantropyCrossExecuteDoAfterEvent(),
            uid,
            target: target,
            used: uid)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };

        if (_doAfter.TryStartDoAfter(doAfterArgs))
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-cross-execute-start"), target, args.User);
    }

    private void OnCrossExecuteDoAfter(
        EntityUid uid,
        LycantropyCrossHuntComponent comp,
        LycantropyCrossExecuteDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } target || TerminatingOrDeleted(target))
            return;

        if (!HasComp<MonsterHunterComponent>(args.User) ||
            !(_mobState.IsCritical(target) || _mobState.IsDead(target)) ||
            !IsLycanVictim(target))
        {
            return;
        }

        args.Handled = true;

        var rewardKey = GetCharacterRewardKey(target);
        EntityUid? polymorphedParent = null;
        if (TryComp<PolymorphedEntityComponent>(target, out var poly) &&
            poly.Parent is { } parent &&
            !TerminatingOrDeleted(parent))
        {
            polymorphedParent = parent;
        }

        PlayCrossStrikeAnimation(args.User, uid, target);
        _audio.PlayPvs(comp.ExecuteSound, target);

        MarkUnrevivable(target);
        if (polymorphedParent != null)
        {
            MarkUnrevivable(polymorphedParent.Value);
            _mobThreshold.SetAllowRevives(polymorphedParent.Value, false);
        }

        if (_proto.TryIndex(PiercingDamageType, out var piercingProto))
        {
            var damage = new DamageSpecifier(piercingProto, comp.ExecuteDamage);
            _damageable.TryChangeDamage(target, damage, ignoreResistances: true, origin: args.User);
        }

        if (!TerminatingOrDeleted(target))
        {
            if (!_mobState.IsDead(target))
                _mobState.ChangeMobState(target, MobState.Dead, origin: args.User);

            _mobThreshold.SetAllowRevives(target, false);
        }

        if (rewardKey != null && _executionRewardedCharacters.Add(rewardKey))
        {
            comp.StoredPoints += comp.PointsOnExecute;
            Dirty(uid, comp);
            _popup.PopupEntity(
                Loc.GetString("popup-lycantropy-cross-execute-reward", ("points", comp.PointsOnExecute), ("total", comp.StoredPoints)),
                target,
                args.User);
        }
        else
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-cross-execute-no-reward"), target, args.User);
        }
    }

    private void OnCrossUseInHand(EntityUid uid, LycantropyCrossHuntComponent comp, UseInHandEvent args)
    {
        if (args.Handled || !HasComp<LycantropyCureImmuneComponent>(args.User))
            return;

        if (TryKissCross(uid, comp, args.User))
            args.Handled = true;
    }

    private void OnCrossGetVerbs(
        EntityUid uid,
        LycantropyCrossHuntComponent comp,
        GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !HasComp<LycantropyCureImmuneComponent>(args.User))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("verb-lycantropy-cross-kiss"),
            Act = () => TryKissCross(uid, comp, args.User),
        });
    }

    private void OnCrossExamined(EntityUid uid, LycantropyCrossHuntComponent comp, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var color = comp.StoredPoints > 0 ? "gold" : "gray";
        args.PushMarkup(Loc.GetString("examine-lycantropy-cross-hunt-points", ("points", comp.StoredPoints), ("color", color)));
    }

    private void OnInfectionAttempt(LycantropyInfectionAttemptEvent args)
    {
        var victim = args.Victim;
        if (TerminatingOrDeleted(victim))
            return;

        var rewardKey = GetCharacterRewardKey(victim);
        if (rewardKey == null || _infectionRewardedCharacters.Contains(rewardKey))
            return;

        var enumerator = _inventory.GetSlotEnumerator(victim);
        while (enumerator.MoveNext(out var slot))
        {
            if (slot.ContainedEntity is not { } item ||
                !TryComp<LycantropyCrossHuntComponent>(item, out var cross))
            {
                continue;
            }

            _infectionRewardedCharacters.Add(rewardKey);
            cross.StoredPoints += cross.PointsOnInfectionAttempt;
            Dirty(item, cross);
            _popup.PopupEntity(
                Loc.GetString("popup-lycantropy-cross-infection-reward", ("points", cross.PointsOnInfectionAttempt), ("total", cross.StoredPoints)),
                victim,
                victim);
            break;
        }
    }

    private bool TryKissCross(EntityUid crossUid, LycantropyCrossHuntComponent comp, EntityUid user)
    {
        if (!HasComp<LycantropyCureImmuneComponent>(user) || !_mobState.IsAlive(user))
            return false;

        var rewardKey = GetCharacterRewardKey(user);
        if (rewardKey == null || !_kissRewardedCharacters.Add(rewardKey))
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-cross-kiss-already"), crossUid, user);
            return true;
        }

        comp.StoredPoints += comp.PointsOnKiss;
        Dirty(crossUid, comp);
        _popup.PopupEntity(
            Loc.GetString("popup-lycantropy-cross-kiss-reward", ("points", comp.PointsOnKiss), ("total", comp.StoredPoints)),
            crossUid,
            user);
        return true;
    }

    private void OnReinforcementUseInHand(
        EntityUid uid,
        LycantropyHunterReinforcementComponent comp,
        UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        if (_lycantropy.GetLivingLycanthropeCount() <= 0)
        {
            _popup.PopupEntity(
                Loc.GetString("popup-lycantropy-hunter-reinforcement-no-targets"),
                args.User,
                args.User);
            return;
        }

        var markers = new List<EntityUid>();
        var markerQuery = EntityQueryEnumerator<CalendarSpawnMarkerComponent>();
        while (markerQuery.MoveNext(out var markerUid, out var marker))
        {
            if (TerminatingOrDeleted(markerUid) ||
                !string.Equals(marker.MarkerId, comp.MarkerId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            markers.Add(markerUid);
        }

        var spawnCoords = markers.Count > 0
            ? Transform(_random.Pick(markers)).Coordinates
            : Transform(args.User).Coordinates;

        Spawn(comp.SpawnerPrototype, spawnCoords);
        _popup.PopupEntity(
            Loc.GetString("popup-lycantropy-hunter-reinforcement-sent"),
            args.User,
            args.User);
        QueueDel(uid);
    }

    private void PlayCrossStrikeAnimation(EntityUid user, EntityUid crossUid, EntityUid target)
    {
        var userXform = Transform(user);
        var targetXform = Transform(target);
        var localPos = new Vector2(0f, -0.5f);

        if (userXform.MapID == targetXform.MapID)
        {
            var targetPos = _transform.GetWorldPosition(targetXform);
            var invMatrix = _transform.GetInvWorldMatrix(userXform);
            var delta = Vector2.Transform(targetPos, invMatrix);

            if (delta.LengthSquared() > 0.0001f)
            {
                localPos = userXform.LocalRotation.RotateVec(delta);
                const float maxVisualLength = 1.5f;
                if (localPos.Length() > maxVisualLength)
                    localPos = localPos.Normalized() * maxVisualLength;
            }
        }

        _melee.DoLunge(user, crossUid, Angle.Zero, localPos, "WeaponArcThrust", predicted: false);
    }

    private void MarkUnrevivable(EntityUid target)
    {
        if (TerminatingOrDeleted(target))
            return;

        var unrevivable = EnsureComp<UnrevivableComponent>(target);
        unrevivable.ReasonMessage = "unrevivable-lycantropy-hunter-cross";
        Dirty(target, unrevivable);
    }

    private string? GetCharacterRewardKey(EntityUid entity)
    {
        if (TerminatingOrDeleted(entity))
            return null;

        var root = entity;
        if (TryComp<PolymorphedEntityComponent>(entity, out var poly) &&
            poly.Parent is { } parent &&
            !TerminatingOrDeleted(parent))
        {
            root = parent;
        }

        if (_mind.TryGetMind(root, out var mindId, out _))
            return $"mind:{mindId}";

        if (root != entity && _mind.TryGetMind(entity, out var entityMindId, out _))
            return $"mind:{entityMindId}";

        return $"ent:{root}";
    }

    private bool IsLycanVictim(EntityUid entity)
    {
        return HasComp<LycantropyComponent>(entity) ||
               HasComp<WerewolfComponent>(entity) ||
               HasComp<LycantropyProgenitorWolfComponent>(entity) ||
               HasComp<LycantropyProgenitorComponent>(entity) ||
               HasComp<LycantropyInfectedComponent>(entity);
    }

    private bool IsLycanAttacker(EntityUid attacker)
    {
        return HasComp<LycantropyComponent>(attacker) ||
               HasComp<WerewolfComponent>(attacker) ||
               HasComp<LycantropyProgenitorWolfComponent>(attacker) ||
               HasComp<LycantropyProgenitorComponent>(attacker);
    }
}
