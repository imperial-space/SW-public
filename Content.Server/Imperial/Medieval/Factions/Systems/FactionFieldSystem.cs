using System.Linq;
using System.Numerics;
using Content.Shared.Imperial.Medieval.Factions;
using Robust.Shared.Player;
using Content.Server.Popups;
using Content.Shared.DoAfter;
using Content.Shared.Imperial.Medieval.Magic.Mana;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Imperial.Medieval.Factions.Prototypes;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Tag;
using Content.Shared.Stacks;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Factions;

public sealed class FactionFieldSystem : EntitySystem
{
    private static readonly TimeSpan PartnerGracePeriod = TimeSpan.FromMinutes(1);
    [Dependency] private readonly MedievalFactionsSystem _factions = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly ManaSystem _mana = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly SharedStackSystem _stacks = default!;
    [Dependency] private readonly TagSystem _tags = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IGameTiming _time = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    public bool IsNearLegionStandard(EntityUid user)
    {
        if (!TryComp<TransformComponent>(user, out var transform) || transform.MapUid == null)
            return false;

        return _lookup.GetEntitiesInRange<LegionCampaignStandardComponent>(transform.Coordinates, 6f)
            .Any(standard => Transform(standard.Owner).Anchored);
    }

    public override void Initialize()
    {
        SubscribeLocalEvent<FactionFieldKitComponent, UseInHandEvent>(OnUse);
        SubscribeLocalEvent<FactionFieldKitComponent, AfterInteractEvent>(OnDeliver);
        SubscribeLocalEvent<FactionFieldKitComponent, InteractUsingEvent>(OnResearch);
        SubscribeLocalEvent<FactionFieldTargetComponent, MobStateChangedEvent>(OnTargetState);
        SubscribeNetworkEvent<RequestFactionFieldKitEvent>(OnRequestKit);
    }

    private void OnRequestKit(RequestFactionFieldKitEvent ev, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } uid || !_factions.TryGetActiveFactionMember(uid) ||
            !TryComp<MedievalFactionMemberComponent>(uid, out var member) ||
            member.EffectiveMenuAccess != FactionMenuAccess.Full ||
            !_factions.TryGetFactionDataContainer(out var data) ||
            !data.Value.Comp.Goals.TryGetValue(member.Faction, out var stages) ||
            stages.FirstOrDefault(stage => stage.Active)?.Completer is not FactionFieldGoal goal ||
            goal.Targets.Count != 0 || goal.Done || goal.NextReplacement > _time.CurTime)
            return;

        if (goal.Kit is { } kit && !TerminatingOrDeleted(kit))
            QueueDel(kit);
        goal.Kit = null;
        UpdateTask(goal);
    }

    private bool IsActive(FactionFieldGoal goal) =>
        _factions.TryGetFactionDataContainer(out var data) &&
        data.Value.Comp.Goals.TryGetValue(goal.Faction, out var stages) &&
        stages.Any(stage => stage.Active && ReferenceEquals(stage.Completer, goal));

    private bool IsMember(EntityUid user, FactionFieldGoal goal) =>
        TryComp<MedievalFactionMemberComponent>(user, out var member) &&
        member.Faction == goal.Faction && _mobs.IsAlive(user);

    private bool CanUse(EntityUid kit, EntityUid user, FactionFieldGoal? goal) =>
        goal != null && !goal.Done && goal.Kit == kit && IsActive(goal) && IsMember(user, goal);

    private void OnUse(EntityUid uid, FactionFieldKitComponent component, UseInHandEvent args)
    {
        if (args.Handled || component.Goal is not { } goal || !CanUse(uid, args.User, goal) || !_hands.IsHolding(args.User, uid))
            return;

        if (goal.Task == FactionFieldTask.Supply)
        {
            args.Handled = true;
            ShowOutstandingMaterials(args.User, goal);
            return;
        }

        if (goal.Task == FactionFieldTask.Patrol)
        {
            args.Handled = true;
            var point = _transform.GetMapCoordinates(args.User);
            if (goal.Origin is not { } start || start.MapId != point.MapId ||
                Vector2.Distance(start.Position, point.Position) < goal.Distance ||
                goal.PatrolPoints.Any(previous => Vector2.Distance(previous.Position, point.Position) < goal.Distance))
            {
                _popup.PopupEntity(Loc.GetString("campaign-patrol-spacing", ("distance", goal.Distance)), args.User, args.User);
                return;
            }

            goal.PatrolPoints.Add(point);
            if (goal.PatrolPoints.Count >= goal.PatrolSites)
                Finish(goal);
            else
            {
                _popup.PopupEntity(Loc.GetString("campaign-patrol-progress",
                    ("done", goal.PatrolPoints.Count), ("total", goal.PatrolSites)), args.User, args.User);
                RefreshProgress();
            }
            return;
        }

        if (goal.Task == FactionFieldTask.Research && goal.ShuffleSamples)
        {
            args.Handled = true;
            ShowNextSample(args.User, goal);
            return;
        }

        if (goal.Task == FactionFieldTask.Channel)
        {
            args.Handled = true;
            Channel(uid, args.User, goal);
            return;
        }

        if (goal.Task == FactionFieldTask.Recon)
        {
            var position = _transform.GetMapCoordinates(args.User);
            if (goal.Origin is not { } origin || position.MapId != origin.MapId)
                return;

            var distance = Vector2.Distance(position.Position, origin.Position);
            if (goal.ReturnDeadline is { } deadline)
            {
                args.Handled = true;
                if (_time.CurTime >= deadline)
                    ResetReturn(goal);
                else if (distance <= 3f)
                    Finish(goal);
                else
                    _popup.PopupEntity(Loc.GetString("collegium-field-return",
                        ("seconds", (int) Math.Ceiling((deadline - _time.CurTime).TotalSeconds)),
                        ("distance", (int) Math.Ceiling(distance))), args.User, args.User);
                return;
            }

            if (distance < goal.Distance)
            {
                _popup.PopupEntity(Loc.GetString("legion-field-recon-too-close"), args.User, args.User);
                return;
            }

            args.Handled = true;
            if (goal.ReturnSeconds > 0)
            {
                goal.ReturnDeadline = _time.CurTime + TimeSpan.FromSeconds(goal.ReturnSeconds);
                _popup.PopupEntity(Loc.GetString("collegium-field-return",
                    ("seconds", goal.ReturnSeconds), ("distance", (int) Math.Ceiling(distance))), args.User, args.User);
                RefreshProgress();
                return;
            }

            Finish(goal);
            return;
        }

        if (goal.Task is FactionFieldTask.Delivery or FactionFieldTask.Diplomacy)
        {
            args.Handled = true;
            if (goal.Task == FactionFieldTask.Diplomacy &&
                (!TryComp<MedievalFactionMemberComponent>(args.User, out var signer) ||
                    signer.EffectiveMenuAccess != FactionMenuAccess.Full))
            {
                _popup.PopupEntity(Loc.GetString("legion-field-fallback-head-only"), args.User, args.User);
                return;
            }

            var local = CanUseLocalFallback(goal);
            if (!local && (goal.DetourAvailableAt == null || _time.CurTime < goal.DetourAvailableAt))
            {
                _popup.PopupEntity(Loc.GetString("legion-field-fallback-unavailable"), args.User, args.User);
                return;
            }

            if (!local || goal.Task == FactionFieldTask.Delivery)
            {
                var distance = local ? goal.Distance : Math.Max(goal.Distance, 60f);
                var location = _transform.GetMapCoordinates(args.User);
                if (goal.Origin is not { } origin || location.MapId != origin.MapId ||
                    Vector2.Distance(location.Position, origin.Position) < distance)
                {
                    _popup.PopupEntity(Loc.GetString("campaign-field-distance", ("distance", distance)), args.User, args.User);
                    return;
                }
            }

            if (goal.Task == FactionFieldTask.Delivery && local)
                Spawn(goal.DeliveryReward, Transform(args.User).Coordinates);

            Finish(goal);
            return;
        }

        if (goal.Task is not (FactionFieldTask.Hunt or FactionFieldTask.Defense) ||
            !TryComp<MedievalFactionMemberComponent>(args.User, out var member) ||
            member.EffectiveMenuAccess != FactionMenuAccess.Full || goal.Targets.Count > 0)
            return;

        if (EntityManager.System<Content.Server.Imperial.Medieval.Mine.DeepMineSystem>().BlocksSummons(args.User))
        {
            _popup.PopupEntity(Loc.GetString("deep-mine-summon-blocked"), args.User, args.User);
            return;
        }

        var center = Transform(args.User).Coordinates;
        var positions = new List<EntityCoordinates>();
        for (var index = 0; index < goal.Enemies.Count; index++)
        {
            var angle = MathF.Tau * index / goal.Enemies.Count;
            var spot = center.Offset(new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * 3f);
            if (!_turf.TryGetTileRef(spot, out var tile) || tile.Value.Tile.IsEmpty ||
                _turf.IsTileBlocked(tile.Value, CollisionGroup.MobMask))
            {
                _popup.PopupEntity(Loc.GetString("legion-field-clear-ground"), args.User, args.User);
                return;
            }
            positions.Add(spot);
        }

        args.Handled = true;
        goal.Kit = null;
        goal.DefensePoint = goal.Task == FactionFieldTask.Defense ? center : null;
        if (goal.DefensePoint != null)
            goal.DefenseSign = Spawn("MedievalFactionDefenseSign", center);
        QueueDel(uid);
        for (var index = 0; index < positions.Count; index++)
        {
            var target = Spawn(goal.Enemies[index], positions[index]);
            goal.Targets.Add(target, false);
            EnsureComp<FactionFieldTargetComponent>(target).Goal = goal;
        }
    }

    private void ResetReturn(FactionFieldGoal goal)
    {
        goal.ReturnDeadline = null;
        if (goal.Kit is { } kit && !TerminatingOrDeleted(kit))
            _popup.PopupEntity(Loc.GetString("collegium-field-charge-expired"), kit);
    }

    private bool CanChargeSite(EntityUid user, FactionFieldGoal goal)
    {
        var position = _transform.GetMapCoordinates(user);
        if (goal.ChargedSites.All(site => site.MapId == position.MapId &&
            Vector2.Distance(site.Position, position.Position) >= goal.Distance))
            return true;

        _popup.PopupEntity(Loc.GetString("collegium-field-site-too-close", ("distance", goal.Distance)), user, user);
        return false;
    }

    private async void Channel(EntityUid kit, EntityUid user, FactionFieldGoal goal)
    {
        if (goal.Channeling || !CanChargeSite(user, goal))
            return;

        if (!TryComp<ManaComponent>(user, out var mana) || !CanPayChannel(mana, goal.ManaCost))
        {
            _popup.PopupEntity(Loc.GetString("collegium-field-not-enough-mana", ("cost", goal.ManaCost)), user, user);
            return;
        }

        goal.Channeling = true;
        try
        {
            var action = new DoAfterArgs(EntityManager, user, 8f, new AwaitedDoAfterEvent(), null, used: kit)
            {
                BreakOnMove = true,
                BreakOnDamage = true,
                NeedHand = true,
            };
            if (await _doAfter.WaitDoAfter(action) != DoAfterStatus.Finished ||
                !CanUse(kit, user, goal) || !_hands.IsHolding(user, kit) ||
                TerminatingOrDeleted(kit) || EntityManager.IsQueuedForDeletion(kit) || !CanChargeSite(user, goal))
                return;

            if (!TryComp<ManaComponent>(user, out mana) || !CanPayChannel(mana, goal.ManaCost))
            {
                _popup.PopupEntity(Loc.GetString("collegium-field-not-enough-mana", ("cost", goal.ManaCost)), user, user);
                return;
            }

            _mana.TryChangeMana(user, mana.Mana - goal.ManaCost, mana);
            goal.ChargedSites.Add(_transform.GetMapCoordinates(user));
            if (goal.ChargedSites.Count >= goal.ChannelSites)
                Finish(goal);
            else
            {
                _popup.PopupEntity(Loc.GetString("collegium-field-site-charged",
                    ("count", goal.ChargedSites.Count), ("total", goal.ChannelSites), ("distance", goal.Distance)), user, user);
                RefreshProgress();
            }
        }
        finally
        {
            goal.Channeling = false;
        }
    }

    private static bool CanPayChannel(ManaComponent mana, float cost) =>
        mana.Mana - mana.CastedSpells.Values.Sum() >= cost;

    private void OnDeliver(EntityUid uid, FactionFieldKitComponent component, AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || component.Goal is not { Task: FactionFieldTask.Delivery } goal ||
            !CanUse(uid, args.User, goal) || args.Target is not { } target ||
            !TryComp<MedievalFactionMemberComponent>(target, out var recipient) ||
            recipient.MemberID == 0 || !IsPotentialPartner(goal, recipient.Faction) ||
            !_factions.TryGetActiveFactionMember(target))
            return;

        args.Handled = true;
        Spawn(goal.DeliveryReward, Transform(target).Coordinates);
        _popup.PopupEntity(Loc.GetString("faction-field-delivered"), target, target);
        Finish(goal);
    }

    private bool IsPotentialPartner(FactionFieldGoal goal, ProtoId<MedievalFactionPrototype> partner)
    {
        if (partner == goal.Faction || partner == "Voluntary" ||
            !_prototypes.TryIndex(goal.Faction, out var home) ||
            !_prototypes.TryIndex(partner, out var other) ||
            home.BlockedRelations.Contains(partner) || other.BlockedRelations.Contains(goal.Faction))
            return false;

        _factions.TryGetRelation(goal.Faction, partner, out var relation);
        return goal.Task == FactionFieldTask.Delivery
            ? relation == "Union" || relation == "Trading"
            : relation != "War";
    }

    private bool CanUseLocalFallback(FactionFieldGoal goal)
    {
        if (!_factions.TryGetFactionDataContainer(out var data))
            return false;

        foreach (var partner in data.Value.Comp.CachedMembers.Keys)
        {
            if (!IsPotentialPartner(goal, partner) || !_factions.GetActiveFactionMembers(partner).Any())
                continue;

            goal.PartnerMissingSince = null;
            return false;
        }

        goal.PartnerMissingSince ??= _time.CurTime;
        return _time.CurTime - goal.PartnerMissingSince.Value >= PartnerGracePeriod;
    }

    private void ShowNextSample(EntityUid user, FactionFieldGoal goal)
    {
        if (goal.SamplesSubmitted >= goal.AcceptedSamples.Count)
            return;

        var sample = _prototypes.Index(goal.AcceptedSamples[goal.SamplesSubmitted]);
        _popup.PopupEntity(Loc.GetString("collegium-field-next-stone",
            ("number", goal.SamplesSubmitted + 1), ("stone", sample.Name)), user, user);
    }

    private void ShowOutstandingMaterials(EntityUid user, FactionFieldGoal goal)
    {
        var outstanding = goal.Materials.Select(pair =>
            Loc.GetString("faction-menu-supply-count",
                ("item", _prototypes.Index(_prototypes.Index(pair.Key).Spawn).Name), ("count", pair.Value)));
        _popup.PopupEntity(Loc.GetString("campaign-supply-outstanding", ("items", string.Join(", ", outstanding))), user, user);
    }

    private void OnResearch(EntityUid uid, FactionFieldKitComponent component, InteractUsingEvent args)
    {
        if (args.Handled || component.Goal is not { Task: FactionFieldTask.Research or FactionFieldTask.Supply } goal ||
            !CanUse(uid, args.User, goal) || EntityManager.IsQueuedForDeletion(args.Used))
            return;

        if (goal.Task == FactionFieldTask.Supply)
        {
            args.Handled = true;
            if (!TryComp<StackComponent>(args.Used, out var stack))
            {
                ShowOutstandingMaterials(args.User, goal);
                return;
            }

            var substitute = goal.Faction == "Miner" && stack.StackTypeId == "MedievalTopaz" &&
                             goal.Materials.ContainsKey("MedievalTopazOre");
            var material = substitute ? "MedievalTopazOre" : stack.StackTypeId;
            if (!goal.Materials.TryGetValue(material, out var remaining))
            {
                ShowOutstandingMaterials(args.User, goal);
                return;
            }

            if (substitute && remaining == 1 &&
                (goal.TopazConfirmation is not { } last || last.User != args.User || last.Item != args.Used ||
                 last.Outstanding != remaining || last.Until <= _time.CurTime))
            {
                goal.TopazConfirmation = (args.User, args.Used, remaining, _time.CurTime + TimeSpan.FromSeconds(8));
                _popup.PopupEntity(Loc.GetString("deep-mine-last-sample"), args.User, args.User);
                return;
            }

            var amount = Math.Min(remaining, substitute ? 2 : stack.Count);
            if (amount <= 0 || !_stacks.Use(args.Used, substitute ? 1 : amount, stack))
                return;

            goal.SamplesSubmitted += amount;
            if (remaining == amount)
                goal.Materials.Remove(material);
            else
                goal.Materials[material] = remaining - amount;

            if (goal.Materials.Count == 0)
                Finish(goal);
            else
            {
                ShowOutstandingMaterials(args.User, goal);
                RefreshProgress();
            }
            return;
        }

        var id = MetaData(args.Used).EntityPrototype?.ID;
        if (goal.ShuffleSamples)
        {
            if (goal.SamplesSubmitted >= goal.AcceptedSamples.Count ||
                goal.AcceptedSamples[goal.SamplesSubmitted].Id != id)
            {
                args.Handled = true;
                ShowNextSample(args.User, goal);
                return;
            }
        }
        else if (goal.AcceptedSamples.Count == 0
            ? !_tags.HasTag(args.Used, goal.SampleTag)
            : id == null || !goal.AcceptedSamples.Contains(id))
            return;

        args.Handled = true;
        QueueDel(args.Used);
        goal.SamplesSubmitted++;
        if (goal.SamplesSubmitted >= goal.RequiredSamples)
            Finish(goal);
        else
        {
            if (goal.ShuffleSamples)
                ShowNextSample(args.User, goal);
            RefreshProgress();
        }
    }

    private void OnTargetState(EntityUid uid, FactionFieldTargetComponent component, ref MobStateChangedEvent args)
    {
        if (component.Goal is { } goal && goal.Targets.ContainsKey(uid))
            goal.Targets[uid] = args.NewMobState == MobState.Dead;
    }

    private void Finish(FactionFieldGoal goal)
    {
        goal.Done = true;
        ClearDefenseSign(goal);
        if (goal.Kit is { } kit)
            QueueDel(kit);
        RefreshProgress();
    }

    private void RefreshProgress()
    {
        if (_factions.TryGetFactionDataContainer(out var data))
            _factions.UpdateGoals(data.Value);
    }

    private void ClearDefenseSign(FactionFieldGoal goal)
    {
        if (goal.DefenseSign is { } sign && !TerminatingOrDeleted(sign))
            QueueDel(sign);
        goal.DefenseSign = null;
    }

    public float UpdateTask(FactionFieldGoal goal)
    {
        if (goal.Done)
            return 1f;

        if (goal.Task == FactionFieldTask.Diplomacy && _factions.TryGetFactionDataContainer(out var data) &&
            data.Value.Comp.Relations.TryGetValue(goal.Faction, out var relations) &&
            relations.Any(pair => pair.Value == "Union" && IsPotentialPartner(goal, pair.Key)))
        {
            goal.Done = true;
            if (goal.Kit is { } orders)
                QueueDel(orders);
            return 1f;
        }

        if (goal.Task is FactionFieldTask.Delivery or FactionFieldTask.Diplomacy)
            CanUseLocalFallback(goal);

        if (goal.Targets.Count > 0)
        {
            if (goal.Targets.Any(target => !target.Value && TerminatingOrDeleted(target.Key)))
            {
                foreach (var target in goal.Targets.Keys)
                    if (!TerminatingOrDeleted(target))
                        QueueDel(target);
                goal.Targets.Clear();
                goal.DefensePoint = null;
                ClearDefenseSign(goal);
                goal.HeldSince = null;
            }
            else
            {
                var defeated = goal.Targets.Count(target => target.Value);
                var fraction = (float) defeated / goal.Targets.Count;
                if (goal.DefensePoint is not { } point)
                    return fraction;

                var position = _transform.ToMapCoordinates(point);
                if (fraction < 1f || !_factions.GetActiveFactionMembers(goal.Faction).Any(member =>
                    {
                        var nearby = _transform.GetMapCoordinates(member.Owner);
                        return nearby.MapId == position.MapId && Vector2.Distance(nearby.Position, position.Position) <= 6f;
                    }))
                {
                    goal.HeldSince = null;
                    return fraction * 0.75f;
                }
                goal.HeldSince ??= _time.CurTime;
                var held = (float) (_time.CurTime - goal.HeldSince.Value).TotalSeconds;
                if (held < 45f)
                    return 0.75f + held / 180f;

                ClearDefenseSign(goal);
                return 1f;
            }
        }

        if (goal.ReturnDeadline is { } deadline && _time.CurTime >= deadline)
            ResetReturn(goal);

        var progress = goal.Task switch
        {
            FactionFieldTask.Patrol => (float) goal.PatrolPoints.Count / Math.Max(1, goal.PatrolSites),
            FactionFieldTask.Channel => (float) goal.ChargedSites.Count / Math.Max(1, goal.ChannelSites),
            FactionFieldTask.Recon => goal.ReturnDeadline == null ? 0f : 0.5f,
            _ => (float) goal.SamplesSubmitted / Math.Max(1, goal.RequiredSamples),
        };
        if (goal.Kit is { } existing && !TerminatingOrDeleted(existing))
            return progress;
        var head = _factions.GetActiveFactionMembers(goal.Faction).FirstOrDefault(member => member.Comp.EffectiveMenuAccess == FactionMenuAccess.Full);
        if (!head.Owner.Valid)
            return progress;

        EntProtoId prototype = goal.KitPrototype ?? (goal.Task switch
        {
            FactionFieldTask.Recon or FactionFieldTask.Patrol => "MedievalFactionReconKit",
            FactionFieldTask.Supply => "MedievalFactionSupplyOrder",
            FactionFieldTask.Research => "MedievalFactionResearchKit",
            FactionFieldTask.Delivery => "MedievalFactionDeliveryKit",
            FactionFieldTask.Diplomacy => "MedievalLegionEmergencyOrders",
            FactionFieldTask.Channel => "MedievalFactionChannelFocus",
            _ => "MedievalFactionThreatRune",
        });
        var kit = Spawn(prototype, Transform(head.Owner).Coordinates);
        EnsureComp<FactionFieldKitComponent>(kit).Goal = goal;
        goal.Kit = kit;
        goal.NextReplacement = _time.CurTime + TimeSpan.FromMinutes(1);
        if (goal.Origin == null && goal.ReturnSeconds > 0)
            goal.DefenseSign = Spawn("MedievalCollegiumReturnSign", Transform(head.Owner).Coordinates);
        goal.Origin ??= _transform.GetMapCoordinates(head.Owner);
        if (goal.Task is FactionFieldTask.Delivery or FactionFieldTask.Diplomacy)
            goal.DetourAvailableAt ??= _time.CurTime + TimeSpan.FromMinutes(5);
        _hands.TryPickupAnyHand(head.Owner, kit);
        return progress;
    }
}

[RegisterComponent]
public sealed partial class LegionCampaignStandardComponent : Component;
