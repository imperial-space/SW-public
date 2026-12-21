using Content.Shared.Imperial.Medieval.Magic.Mana;
using System.Linq;
using Content.Shared.Actions.Components;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.MouseInput.Events;
using Content.Shared.Mind;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Robust.Shared.Map;
using Content.Shared.Projectiles;

namespace Content.Shared.Imperial.Medieval.Magic;


public abstract partial class SharedMedievalMagicSystem : EntitySystem
{
    [Dependency] private readonly SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private readonly SharedProjectileSystem _projectilePresentation = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _speedModifierSystem = default!;
    [Dependency] private readonly SharedTransformSystem _transformSystem = default!;
    [Dependency] private readonly SharedMindSystem _mindSystem = default!;
    [Dependency] private readonly SharedHandsSystem _handsSystem = default!;
    [Dependency] private readonly SharedPopupSystem _popupSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        #region Do Afters

        SubscribeLocalEvent<MedievalSpellCasterComponent, MedievalInstantSpawnDoAfterEvent>(OnSpellDoAfterCast);
        SubscribeLocalEvent<MedievalSpellCasterComponent, MedievalCastSpawnSpellDoAfterEvent>(OnSpellDoAfterCast);
        SubscribeLocalEvent<MedievalSpellCasterComponent, MedievalSpawnInHandSpellDoAfterEvent>(OnSpellDoAfterCast);
        SubscribeLocalEvent<MedievalSpellCasterComponent, MedievalCastTeleportSpellDoAfterEvent>(OnSpellDoAfterCast);
        SubscribeLocalEvent<MedievalSpellCasterComponent, MedievalSpawnAimingEntityDoAfterEvent>(OnSpellDoAfterCast);
        SubscribeLocalEvent<MedievalSpellCasterComponent, MedievalCastLightningSpellDoAfterEvent>(OnSpellDoAfterCast);
        SubscribeLocalEvent<MedievalSpellCasterComponent, MedievalCastProjectileSpellDoAfterEvent>(OnSpellDoAfterCast);
        SubscribeLocalEvent<MedievalSpellCasterComponent, MedievalCastHomingProjectilesSpellDoAfterEvent>(OnSpellDoAfterCast);
        SubscribeLocalEvent<MedievalSpellCasterComponent, MedievalCastEntityTargetProjectileSpellDoAfterEvent>(OnSpellDoAfterCast);

        #endregion

        #region Relay

        SubscribeLocalEvent<MedievalSpellCasterComponent, MousePositionRefreshEvent>(OnMousePositionResponse);

        #endregion

        SubscribeLocalEvent<MedievalSpellCasterComponent, RefreshMovementSpeedModifiersEvent>(OnRefresh);

        InitializeTargetSpells();
        InitializeInstantSpells();
        InitializeEntityAimingSpells();
    }

    protected virtual void OnSpellDoAfterCast(EntityUid uid, MedievalSpellCasterComponent component, MedievalSpellDoAfterEvent args)
    {
        RemCompDeferred<MedievalCastFacingComponent>(uid);

        if (args.Handled) return;

        var casterComponent = EnsureComp<MedievalSpellCasterComponent>(uid);
        var spellData = GetSpellData(args);
        casterComponent.SpeedModifiers.Remove(spellData.CastSpeedModifier);

        Dirty(uid, casterComponent);

        _speedModifierSystem.RefreshMovementSpeedModifiers(uid);

        if (args.Cancelled)
        {
            RejectProjectilePresentation(spellData, uid);
            RaiseSpellCastFailed(GetEntity(spellData.Action), uid);
            return;
        }

        if (_handsSystem.TryGetEmptyHand(args.User, out _) == false)
        {
            _popupSystem.PopupClient(Loc.GetString("medieval-magic-free-hand-required"), args.User);
            RejectProjectilePresentation(spellData, uid);
            RaiseSpellCastFailed(GetEntity(spellData.Action), uid);
            return;
        }

        // Capacity reductions or a removed reservation must not permit a free completed cast.
        var action = GetEntity(spellData.Action);
        if (!EntityManager.EntityExists(action))
        {
            RaiseSpellCastFailed(action, uid);
            return;
        }

        if (HasComp<ManaDrainSpellComponent>(action) && !HasManaReservation(uid, action))
        {
            RaiseSpellCastFailed(action, uid);
            return;
        }

        CastSpell(args);
    }

    private bool HasManaReservation(EntityUid uid, EntityUid action)
    {
        return TryComp<ManaReservationComponent>(uid, out var reservations) &&
               reservations.CastedSpells.ContainsKey(action);
    }

    private void OnRefresh(EntityUid uid, MedievalSpellCasterComponent component, RefreshMovementSpeedModifiersEvent args)
    {
        var speedModifier = component.SpeedModifiers.Aggregate(1.0f, (acc, next) => next < acc ? next : acc);

        args.ModifySpeed(speedModifier, speedModifier);
    }

    private void OnMousePositionResponse(EntityUid uid, MedievalSpellCasterComponent component, MousePositionRefreshEvent args)
    {
        if (!_mindSystem.TryGetMind(uid, out var mind, out var _)) return;
        if (!TryComp<ActionsContainerComponent>(mind, out var actionsContainerComponent)) return;

        var ev = new MedievalSpellRelayEvent<MousePositionRefreshEvent>(args);

        foreach (var action in actionsContainerComponent.Container.ContainedEntities)
            RaiseLocalEvent(action, ev);
    }

    #region Helpers

    protected bool PassesSpellPrerequisites(
        EntityUid spell,
        EntityUid performer,
        EntityCoordinates target,
        bool isContinuation = false)
    {
        if (!EntityManager.System<Content.Shared.Imperial.Medieval.Boss.SharedBossArenaRulesSystem>().CanCast(spell, performer, target))
        {
            _popupSystem.PopupClient(Loc.GetString("boss-arena-spell-disabled"), performer, performer);
            return false;
        }
        var ev = new MedievalBeforeCastSpellEvent(performer, target)
        {
            IsContinuation = isContinuation
        };
        RaiseLocalEvent(spell, ref ev);

        if (ev.Cancelled ||
            _handsSystem.TryGetEmptyHand(performer, out _) == false)
        {
            if (ev.HasResourceReservation)
                RaiseSpellCastFailed(spell, performer);
            return false;
        }

        return true;
    }

    private void RejectProjectilePresentation(MedievalSpellData data, EntityUid performer)
    {
        if (data is MedievalProjectileSpellData or MedievalEntityTargetProjectileSpellData)
            _projectilePresentation.CompletePrediction(data.Action, data.InputTick, performer, false);
    }

    protected void RaiseSpellCastFailed(EntityUid action, EntityUid performer)
    {
        if (TryComp<MedievalSpellCasterComponent>(performer, out var caster))
        {
            caster.TargetStack.Remove(action);
            caster.SpellStack.Remove(action);
        }

        RaiseLocalEvent(action, new MedievalFailCastSpellEvent
        {
            Action = action,
            Performer = performer
        });
    }

    protected bool TryStartSpellDoAfter(
        EntityUid performer,
        EntityUid action,
        MedievalSpellCasterComponent caster,
        float speedModifier,
        DoAfterArgs doAfterArgs)
    {
        if (_doAfterSystem.TryStartDoAfter(doAfterArgs))
        {
            _speedModifierSystem.RefreshMovementSpeedModifiers(performer);
            return true;
        }

        caster.SpeedModifiers.Remove(speedModifier);
        Dirty(performer, caster);
        _speedModifierSystem.RefreshMovementSpeedModifiers(performer);
        RaiseSpellCastFailed(action, performer);
        return false;
    }

    protected MedievalSpellData GetSpellData(MedievalSpellDoAfterEvent ev)
    {
        return ev switch
        {
            MedievalCastProjectileSpellDoAfterEvent projectileSpellDoAfterEvent => projectileSpellDoAfterEvent.SpellData,
            MedievalCastSpawnSpellDoAfterEvent spawnSpellDoAfterEvent => spawnSpellDoAfterEvent.SpellData,
            MedievalCastTeleportSpellDoAfterEvent teleportSpellDoAfterEvent => teleportSpellDoAfterEvent.SpellData,
            MedievalSpawnInHandSpellDoAfterEvent spawnInHandSpellDoAfterEvent => spawnInHandSpellDoAfterEvent.SpellData,
            MedievalInstantSpawnDoAfterEvent instantSpawnDoAfterEvent => instantSpawnDoAfterEvent.SpellData,
            MedievalCastHomingProjectilesSpellDoAfterEvent homingProjectilesSpellDoAfterEvent => homingProjectilesSpellDoAfterEvent.SpellData,
            MedievalCastEntityTargetProjectileSpellDoAfterEvent entityTargetProjectileSpellDoAfterEvent => entityTargetProjectileSpellDoAfterEvent.SpellData,
            MedievalCastLightningSpellDoAfterEvent lightningSpellDoAfterEvent => lightningSpellDoAfterEvent.SpellData,
            MedievalSpawnAimingEntityDoAfterEvent spawnAimingEntityDoAfterEvent => spawnAimingEntityDoAfterEvent.SpellData,
            _ => throw new ArgumentOutOfRangeException("Cannot find upcast method")
        };
    }

    #region Cast Spell

    protected virtual void CastSpell(MedievalSpellDoAfterEvent args)
    {
        switch (args)
        {
            case MedievalCastProjectileSpellDoAfterEvent projectileSpell:
                CastProjectileSpell(projectileSpell.SpellData);
                break;
            case MedievalCastSpawnSpellDoAfterEvent spawnSpell:
                CastSpawnSpell(spawnSpell.SpellData);
                break;
            case MedievalCastTeleportSpellDoAfterEvent teleportSpell:
                CastTeleportSpell(teleportSpell.SpellData);
                break;
            case MedievalSpawnInHandSpellDoAfterEvent spawnInHandSpell:
                CastSpawnInHandSpell(spawnInHandSpell.SpellData);
                break;
            case MedievalInstantSpawnDoAfterEvent instantSpawnSpell:
                CastInstantSpawnSpell(instantSpawnSpell.SpellData);
                break;
            case MedievalCastHomingProjectilesSpellDoAfterEvent homingProjectilesEvent:
                CastHomingProjectilesSpell(homingProjectilesEvent.SpellData);
                break;
            case MedievalCastEntityTargetProjectileSpellDoAfterEvent entityTargetProjectileEvent:
                CastEntityTargetProjectileSpell(entityTargetProjectileEvent.SpellData);
                break;
            case MedievalCastLightningSpellDoAfterEvent lightningSpellEvent:
                CastLightningSpell(lightningSpellEvent.SpellData);
                break;
            case MedievalSpawnAimingEntityDoAfterEvent spawnAimingEntityDoAfterEvent:
                CastSpawnAimingEntitySpell(spawnAimingEntityDoAfterEvent.SpellData);
                break;
        }
    }

    protected void CastSpell(MedievalSpellData args)
    {
        switch (args)
        {
            case MedievalSpawnSpellData spawnSpellData:
                CastSpawnSpell(spawnSpellData);
                break;
            case MedievalSpawnInHandSpellData spawnInHandSpellData:
                CastSpawnInHandSpell(spawnInHandSpellData);
                break;
            case MedievalTeleportSpellData teleportSpellData:
                CastTeleportSpell(teleportSpellData);
                break;
            case MedievalProjectileSpellData projectileSpellData:
                CastProjectileSpell(projectileSpellData);
                break;
            case MedievalInstantSpawnData instantSpawnSpellData:
                CastInstantSpawnSpell(instantSpawnSpellData);
                break;
            case MedievalHomingProjectilesSpellData homingProjectilesSpellData:
                CastHomingProjectilesSpell(homingProjectilesSpellData);
                break;
            case MedievalEntityTargetProjectileSpellData entityTargetProjectileSpellData:
                CastEntityTargetProjectileSpell(entityTargetProjectileSpellData);
                break;
            case MedievalLightningSpellData lightningSpellData:
                CastLightningSpell(lightningSpellData);
                break;
            case MedievalSpawnAimingEntityData spawnAimingEntityData:
                CastSpawnAimingEntitySpell(spawnAimingEntityData);
                break;
        }
    }

    #endregion

    #region Server/Client implementation

    protected virtual void AddToStack(EntityUid uid, Dictionary<TimeSpan, MedievalSpellSpeech>? el)
    {
    }

    #endregion

    #endregion
}
