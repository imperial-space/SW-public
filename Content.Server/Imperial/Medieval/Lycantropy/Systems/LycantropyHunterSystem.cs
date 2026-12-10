using System.Linq;
using Content.Server.Humanoid;
using Content.Server.Imperial.Medieval.Trading;
using Content.Server.Imperial.Medieval.TTS;
using Content.Server.Preferences.Managers;
using Content.Server.Popups;
using Content.Shared.Damage;
using Content.Shared.Destructible;
using Content.Shared.Humanoid;
using Content.Shared.Imperial.Medieval.Lycantropy;
using Content.Shared.Imperial.Medieval.Trading;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Mind;
using Content.Shared.Physics;
using Content.Shared.Preferences;
using Content.Shared.UserInterface;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server.Imperial.Medieval.Lycantropy;

public sealed class LycantropyHunterSystem : EntitySystem
{
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly HumanoidAppearanceSystem _humanoidAppearance = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly MetaDataSystem _metadata = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IServerPreferencesManager _preferences = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly TradingSystem _trading = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly MedievalTtsSystem _tts = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LycantropyMonsterHunterComponent, PlayerAttachedEvent>(OnHunterAttached);
        SubscribeLocalEvent<LycantropyHunterShopPlacerComponent, AfterInteractEvent>(OnPlacerAfterInteract);
        SubscribeLocalEvent<LycantropyHunterShopComponent, ActivatableUIOpenAttemptEvent>(OnHunterShopOpenAttempt);
        SubscribeLocalEvent<LycantropyHunterShopComponent, DamageChangedEvent>(OnHunterShopDamageChanged);
        SubscribeLocalEvent<LycantropyHunterShopComponent, DestructionEventArgs>(OnHunterShopDestroyed);
    }

    private void OnHunterAttached(
        EntityUid uid,
        LycantropyMonsterHunterComponent component,
        PlayerAttachedEvent args)
    {
        if (component.ProfileApplied)
            return;

        if (!TryComp<HumanoidAppearanceComponent>(uid, out var humanoid))
            return;

        var profile = GetSavedOrRandomProfile(args.Player.UserId, out var randomProfile);
        var appearance = HumanoidCharacterAppearance.EnsureValid(profile.Appearance, humanoid.Species, profile.Sex);
        var hunterProfile = profile
            .WithSpecies(humanoid.Species)
            .WithCharacterAppearance(appearance);

        _metadata.SetEntityName(uid, hunterProfile.Name);
        if (_mind.TryGetMind(args.Player, out var mindUid, out var mind))
        {
            mind.CharacterName = hunterProfile.Name;
            Dirty(mindUid, mind);
        }

        _humanoidAppearance.LoadProfile(uid, hunterProfile, humanoid);
        _tts.ApplyProfileVoice(uid, profile, randomProfile);
        component.ProfileApplied = true;
    }

    private HumanoidCharacterProfile GetSavedOrRandomProfile(NetUserId userId, out bool randomProfile)
    {
        if (_preferences.TryGetCachedPreferences(userId, out var preferences))
        {
            var profiles = preferences.Characters.Values
                .OfType<HumanoidCharacterProfile>()
                .Where(profile => !string.IsNullOrWhiteSpace(profile.Name))
                .ToList();

            if (profiles.Count > 0)
            {
                randomProfile = false;
                return _random.Pick(profiles);
            }
        }

        randomProfile = true;
        return HumanoidCharacterProfile.RandomWithSpecies();
    }

    private void OnPlacerAfterInteract(EntityUid uid, LycantropyHunterShopPlacerComponent comp, AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach)
            return;

        if (!HasComp<LycantropyMonsterHunterComponent>(args.User))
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

        foreach (var _ in _lookup.GetEntitiesInRange<LycantropyDirewolfLairComponent>(spawnCoords, comp.CheckRadius))
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-blocked"), args.User, args.User);
            args.Handled = true;
            return;
        }

        var shopUid = Spawn(comp.ShopPrototype, spawnCoords);
        if (TryComp<TradingComponent>(shopUid, out var trading))
        {
            _trading.BindTradingPit((shopUid, trading), args.User);
            _metadata.SetEntityName(shopUid, Loc.GetString("ent-MedievalHunterShopHole"));
        }

        _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-placed"), shopUid, args.User);
        QueueDel(uid);
        args.Handled = true;
    }

    private void OnHunterShopOpenAttempt(
        EntityUid uid,
        LycantropyHunterShopComponent comp,
        ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        if (!HasComp<LycantropyMonsterHunterComponent>(args.User))
        {
            args.Cancel();
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-access-denied"), uid, args.User);
            return;
        }

        if (TryComp<TradingComponent>(uid, out var trading) &&
            trading.AccountOwner is { } ownerMind &&
            (!_mind.TryGetMind(args.User, out var userMind, out _) || userMind != ownerMind))
        {
            args.Cancel();
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-hunter-shop-access-denied"), uid, args.User);
        }
    }

    private void OnHunterShopDamageChanged(
        EntityUid uid,
        LycantropyHunterShopComponent comp,
        DamageChangedEvent args)
    {
        if (args.DamageIncreased && args.Origin is { } origin && !TerminatingOrDeleted(origin))
            comp.LastAttacker = origin;
    }

    private void OnHunterShopDestroyed(
        EntityUid uid,
        LycantropyHunterShopComponent comp,
        DestructionEventArgs args)
    {
        var attacker = args.Performer ?? comp.LastAttacker;
        if (attacker is not { } killer || TerminatingOrDeleted(killer))
            return;

        if (!IsLycanAttacker(killer))
            return;

        Spawn(comp.DirewolfLairPrototype, Transform(uid).Coordinates);
    }

    private bool IsLycanAttacker(EntityUid attacker)
    {
        return HasComp<LycantropyComponent>(attacker) ||
               HasComp<WerewolfComponent>(attacker) ||
               HasComp<LycantropyProgenitorWolfComponent>(attacker) ||
               HasComp<LycantropyProgenitorComponent>(attacker);
    }
}
