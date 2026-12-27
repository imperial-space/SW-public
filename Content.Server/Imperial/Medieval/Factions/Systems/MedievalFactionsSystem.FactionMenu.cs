using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Server.Actions;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.CombatStance;
using Content.Server.MedievalPasport;
using Content.Server.MedievalPasport.Components;
using Content.Server.Mind;
using Content.Server.Popups;
using Content.Server.Roles.Jobs;
using Content.Server.Station.Components;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Imperial.Medieval.Factions.Prototypes;
using Content.Shared.GameTicking;
using Content.Shared.Imperial.Medieval.IdentityManagement;
using Content.Shared.Imperial.Medieval.Magic.Mana;
using Robust.Server.Audio;
using Robust.Server.Player;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Content.Shared.Mobs.Systems;
using Content.Shared.SSDIndicator;
using Robust.Shared.Player;
using Content.Shared.Damage;
using Content.Shared.Damage.Events;
using Content.Shared.Imperial.Medieval.Construction;
using Content.Shared.FixedPoint;

namespace Content.Server.Imperial.Medieval.Factions;

public sealed partial class MedievalFactionsSystem
{
    [Dependency] private readonly JobSystem _job = default!;
    [Dependency] private readonly MindSystem _mind = default!;
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IEntitySystemManager _entity = default!;

    private int _nextId = 1;

    private void DeliverGoalRewards(Entity<FactionDataContainerComponent> cont, ProtoId<MedievalFactionPrototype> faction, FactionGoalData goal)
    {
        if (goal.RewardsDelivered || goal.Rewards.Count == 0)
            return;
        if (!cont.Comp.CachedMembers.TryGetValue(faction, out var members))
            return;

        EntityUid? recipient = null;
        var bestPriority = int.MinValue;
        var mobState = EntityManager.System<MobStateSystem>();
        foreach (var member in members)
        {
            if (!GetFactionMemberById(member.Key, out var uid) || uid == null ||
                !TryComp<MedievalFactionMemberComponent>(uid, out var factionMember) || factionMember.Faction != faction ||
                !_sharedPlayerManager.TryGetSessionByEntity(uid.Value, out _) || mobState.IsDead(uid.Value) ||
                (TryComp<SSDIndicatorComponent>(uid, out var ssd) && ssd.IsSSD) ||
                factionMember.Priority <= bestPriority)
                continue;
            recipient = uid.Value;
            bestPriority = factionMember.Priority;
        }

        if (recipient == null)
            return;
        foreach (var reward in goal.Rewards)
            Spawn(reward, Transform(recipient.Value).Coordinates);
        goal.RewardsDelivered = true;
        _popup.PopupEntity(Loc.GetString("faction-goal-reward-delivered"), recipient.Value, recipient.Value);
    }

    private void InitializeMenu()
    {
        SubscribeLocalEvent<MedievalFactionMemberComponent, StartupFactionDataEvent>(OnFriendsInit);
        SubscribeLocalEvent<MedievalFactionMemberComponent, EntityTerminatingEvent>(OnFriendsTerminating);
        SubscribeLocalEvent<MedievalFactionMemberComponent, DamageModifyEvent>(OnFactionGoalDamage);
        SubscribeLocalEvent<MedievalFactionMemberComponent, StaminaModifyEvent>(OnFactionGoalStamina);
        SubscribeLocalEvent<MedievalFactionMemberComponent, ManaNaturalRecoveryEvent>(OnFactionGoalManaRecovery);
        SubscribeLocalEvent<MedievalFactionMemberComponent, GetConstructionSpeedModifiersEvent>(OnFactionGoalConstruction);

        SubscribeNetworkEvent<SetFactionMemberObjectiveMessage>(OnSetObjective);
        SubscribeNetworkEvent<SetFactionMemberGroupMessage>(OnSetGroup);
        SubscribeNetworkEvent<RemoveFactionMemberMessage>(OnMemberRemoved);
        SubscribeNetworkEvent<SetGroupLeaderMessage>(OnSetLeader);
    }

    private void OnFactionGoalDamage(EntityUid uid, MedievalFactionMemberComponent comp, ref DamageModifyEvent args)
    {
        if (!TryGetFactionDataContainer(out var data) || !data.Value.Comp.Goals.TryGetValue(comp.Faction, out var goals))
            return;
        var physical = 1f;
        var thermal = 1f;
        var poison = 1f;
        var radiation = 1f;
        var shock = 1f;
        foreach (var goal in goals)
            if (goal.Completed && goal.Bonus != null)
            {
                physical *= Math.Clamp(goal.Bonus.PhysicalDamageMultiplier, 0.1f, 1f);
                thermal *= Math.Clamp(goal.Bonus.HeatDamageMultiplier, 0.1f, 1f);
                poison *= Math.Clamp(goal.Bonus.PoisonDamageMultiplier, 0.1f, 1f);
                radiation *= Math.Clamp(goal.Bonus.RadiationDamageMultiplier, 0.1f, 1f);
                shock *= Math.Clamp(goal.Bonus.ShockDamageMultiplier, 0.1f, 1f);
            }
        if (comp.Faction == "Legion" && EntityManager.System<FactionFieldSystem>().IsNearLegionStandard(uid))
            physical *= 0.94f;
        ScaleDamage(args, "Blunt", physical);
        ScaleDamage(args, "Slash", physical);
        ScaleDamage(args, "Piercing", physical);
        ScaleDamage(args, "Heat", thermal);
        ScaleDamage(args, "Cold", thermal);
        ScaleDamage(args, "Poison", poison);
        ScaleDamage(args, "Radiation", radiation);
        ScaleDamage(args, "Shock", shock);
    }

    private static void ScaleDamage(DamageModifyEvent args, string type, float multiplier)
    {
        if (multiplier < 1f && args.Damage.DamageDict.TryGetValue(type, out var amount) && amount > 0)
            args.Damage.DamageDict[type] = FixedPoint2.New(amount.Float() * multiplier);
    }

    private void OnFactionGoalStamina(EntityUid uid, MedievalFactionMemberComponent comp, StaminaModifyEvent args)
    {
        if (args.Damage <= 0 || !TryGetFactionDataContainer(out var data) ||
            !data.Value.Comp.Goals.TryGetValue(comp.Faction, out var goals))
            return;
        foreach (var goal in goals)
            if (goal.Completed && goal.Bonus != null)
                args.Damage *= Math.Clamp(goal.Bonus.StaminaDamageMultiplier, 0.1f, 1f);
    }

    private void OnFactionGoalManaRecovery(EntityUid uid, MedievalFactionMemberComponent comp, ref ManaNaturalRecoveryEvent args)
    {
        if (!TryGetFactionDataContainer(out var data) || !data.Value.Comp.Goals.TryGetValue(comp.Faction, out var goals))
            return;

        foreach (var goal in goals)
            if (goal.Completed && goal.Bonus != null)
                args.Multiplier *= Math.Clamp(goal.Bonus.ManaRecoveryMultiplier, 1f, 2f);
    }

    public float GetFarmFoodDurationMultiplier(EntityUid user)
    {
        if (!TryComp<MedievalFactionMemberComponent>(user, out var member) ||
            !TryGetFactionDataContainer(out var data) ||
            !data.Value.Comp.Goals.TryGetValue(member.Faction, out var goals))
            return 1f;

        var duration = 1f;
        foreach (var goal in goals)
            if (goal.Completed && goal.Bonus != null)
                duration *= Math.Clamp(goal.Bonus.FarmFoodDurationMultiplier, 1f, 2f);
        return duration;
    }

    public int ApplyContractBonus(EntityUid user, int reward)
    {
        if (!TryComp<MedievalFactionMemberComponent>(user, out var member) ||
            !TryGetFactionDataContainer(out var data) || !data.Value.Comp.Goals.TryGetValue(member.Faction, out var goals))
            return reward;
        var multiplier = 1f;
        foreach (var goal in goals)
            if (goal.Completed && goal.Bonus != null)
                multiplier *= Math.Clamp(goal.Bonus.ContractRewardMultiplier, 1f, 2f);
        return (int) MathF.Round(reward * multiplier);
    }

    public int GetGuildPurchaseRebate(EntityUid user, int price)
    {
        if (!TryComp<MedievalFactionMemberComponent>(user, out var member) ||
            !TryGetFactionDataContainer(out var data) || !data.Value.Comp.Goals.TryGetValue(member.Faction, out var goals))
            return 0;
        var rebate = 0f;
        foreach (var goal in goals)
            if (goal.Completed && goal.Bonus != null)
                rebate += goal.Bonus.GuildPurchaseRebate;

        if (member.Faction == "Legion" && _inventory.TryGetSlotEntity(user, "belt", out var belt) &&
            HasComp<LegionMerchantBeltComponent>(belt))
            rebate += 0.05f;

        return (int) decimal.Floor(price * (decimal) Math.Clamp(rebate, 0f, 0.25f));
    }

    private void OnFactionGoalConstruction(EntityUid uid, MedievalFactionMemberComponent comp, ref GetConstructionSpeedModifiersEvent args)
    {
        if (!TryGetFactionDataContainer(out var data) || !data.Value.Comp.Goals.TryGetValue(comp.Faction, out var goals))
            return;
        foreach (var goal in goals)
            if (goal.Completed && goal.Bonus != null)
                args.Modifier *= Math.Clamp(goal.Bonus.ConstructionTimeMultiplier, 0.1f, 1f);
    }

    private void OnFriendsInit(EntityUid uid, MedievalFactionMemberComponent comp, StartupFactionDataEvent args)
    {
        if (!EnsureFactionDataContainer(out var container))
            return;

        comp.MemberID = _nextId;
        _nextId++;

        var data = new FactionMemberData()
        {
            Name = Name(uid),
            Job = args.Job,
            JobPrefix = args.JobPrefix,
            Faction = comp.Faction
        };
        container.Value.Comp.CachedMembers.GetOrNew(comp.Faction).Add(comp.MemberID, data);

        if (comp.Faction != "Voluntary")
            _action.AddAction(uid, ref comp.FactionMenuActionEntity, comp.FactionMenuAction);

        Dirty(uid, comp);
        RefreshFactionMenu(comp.Faction);

        if (!TryComp<IdentityRequiresKnowledgeComponent>(uid, out var selfIdent))
            return;

        foreach (var item in container.Value.Comp.CachedMembers.GetOrNew(comp.Faction))
        {
            if (!GetFactionMemberById(item.Key, out var ent))
                continue;

            if (!TryComp<IdentityRequiresKnowledgeComponent>(ent, out var ident))
                continue;

            ident.KnownIds.Add(selfIdent.Identifier);
            selfIdent.KnownIds.Add(ident.Identifier);
            Dirty(ent.Value, ident);
        }
        if (comp.EffectiveMenuAccess == FactionMenuAccess.Full)
            _action.AddAction(uid, "FactionRadialPointsMenu");
        Dirty(uid, selfIdent);
    }

    private void OnFriendsTerminating(EntityUid uid, MedievalFactionMemberComponent comp, EntityTerminatingEvent args)
    {
        if (!TryGetFactionMemberData(comp.MemberID, out var data))
            return;

        data.Dead = true;
        RefreshFactionMenu(comp.Faction);
    }

    private void OnSetObjective(SetFactionMemberObjectiveMessage args, EntitySessionEventArgs session)
    {
        if (session.SenderSession.AttachedEntity is not { } sender || !TryGetActiveFactionMember(sender) ||
            !TryComp<MedievalFactionMemberComponent>(sender, out var actor) || actor.Faction != args.Faction ||
            args.Group == FactionMemberGroup.None || !Enum.IsDefined(args.Group) ||
            (actor.EffectiveMenuAccess != FactionMenuAccess.Full &&
                (actor.EffectiveMenuAccess != FactionMenuAccess.Group ||
                    !TryGetFactionMemberData(actor.MemberID, out var ownData) || ownData.Group != args.Group)) ||
            !EnsureFactionDataContainer(out var ent))
            return;
        var dict = ent.Value.Comp.Objectives.GetOrNew(args.Faction);
        if (dict.TryGetValue(args.Group, out _))
            dict[args.Group] = args.Objective;
        else
            dict.Add(args.Group, args.Objective);

        foreach (var item in ent.Value.Comp.CachedMembers.GetOrNew(args.Faction).Where(x => x.Value.Group == args.Group))
        {
            if (GetFactionMemberById(item.Key, out var uid))
            {
                _audio.PlayGlobal(new SoundPathSpecifier("/Audio/Imperial/Medieval/faction_group_assigned.ogg"), uid.Value);
                _popup.PopupEntity(Loc.GetString("faction-menu-new-task"), uid.Value, uid.Value, Shared.Popups.PopupType.Medium);
            }
        }

        RefreshFactionMenu(args.Faction);
    }

    private bool CanManageFactionMember(EntitySessionEventArgs session, int target, out MedievalFactionMemberComponent? actor)
    {
        actor = null;
        return session.SenderSession.AttachedEntity is { } sender && TryGetActiveFactionMember(sender) &&
            TryComp(sender, out actor) && actor.EffectiveMenuAccess == FactionMenuAccess.Full &&
            TryGetFactionMemberData(target, out var targetData) && targetData.Faction == actor.Faction;
    }

    private void OnSetGroup(SetFactionMemberGroupMessage args, EntitySessionEventArgs session)
    {
        if (!CanManageFactionMember(session, args.Ent, out _) || !Enum.IsDefined(args.Group))
            return;
        if (!GetFactionMemberById(args.Ent, out var uid))
            return;
        if (!uid.Value.IsValid())
            return;
        if (!TryComp<MedievalFactionMemberComponent>(uid, out var comp))
            return;
        if (!TryGetFactionMemberData(args.Ent, out var data))
            return;
        var newgroup = args.Group;
        _entity.GetEntitySystem<CombatStancePointTestSystem>().GroupChanged(uid.Value, comp.Faction, newgroup, data.Group);
        data.Group = args.Group;
        data.Leader = args.Group == FactionMemberGroup.None ? false : data.Leader;
        if (comp.MenuAccess != FactionMenuAccess.Full)
            comp.MenuAccess = args.Group == FactionMemberGroup.None ? FactionMenuAccess.None : (data.Leader ? FactionMenuAccess.Group : FactionMenuAccess.None);

        _audio.PlayGlobal(new SoundPathSpecifier("/Audio/Imperial/Medieval/faction_group_assigned.ogg"), uid.Value);
        _popup.PopupEntity(Loc.GetString("faction-menu-new-group"), uid.Value, uid.Value, Shared.Popups.PopupType.Medium);

        Dirty(uid.Value, comp);
        RefreshFactionMenu(comp.Faction);
    }

    private void OnMemberRemoved(RemoveFactionMemberMessage args, EntitySessionEventArgs session)
    {
        if (!CanManageFactionMember(session, args.Ent, out var actor) || actor == null ||
            actor.MemberID != args.Performer || actor.MemberID == args.Ent)
            return;
        if (!GetFactionMemberById(args.Ent, out var uid))
        {
            if (!TryGetFactionMemberData(args.Ent, out var data) || !EnsureFactionDataContainer(out var cont))
                return;
            var fact = data.Faction;
            cont.Value.Comp.CachedMembers.GetOrNew(data.Faction).Remove(args.Ent);
            RefreshFactionMenu(fact);

            return;
        }
        if (!TryGetFactionMemberData(args.Performer, out var headData))
            return;
        if (TryGetFactionMemberData(args.Ent, out var memberdata))
        {
            _entity.GetEntitySystem<CombatStancePointTestSystem>().MemberRemoved(uid.Value, memberdata.Faction, memberdata.Group);
        }
        if (args.Headhunt)
        {
            if (TryComp<MedievalFactionMemberComponent>(uid, out var comp) && _mind.TryGetMind(uid.Value, out var mindId, out _) && _job.MindTryGetJob(mindId, out var job))
                AddWanted(uid.Value, job.ID, headData.Name, args.Details, comp.Faction);
        }

        SetJob(uid.Value, "Voluntary", Loc.GetString("faction-menu-no-job"));
    }

    private void OnSetLeader(SetGroupLeaderMessage args, EntitySessionEventArgs session)
    {
        if (!CanManageFactionMember(session, args.Ent, out _))
            return;
        if (!GetFactionMemberById(args.Ent, out var uid))
            return;
        if (!uid.Value.IsValid())
            return;
        if (!TryComp<MedievalFactionMemberComponent>(uid, out var comp))
            return;
        if (!TryGetFactionMemberData(args.Ent, out var data))
            return;

        data.Leader = args.Leader;
        if (comp.MenuAccess != FactionMenuAccess.Full)
            comp.MenuAccess = args.Leader ? FactionMenuAccess.Group : FactionMenuAccess.None;
        Dirty(uid.Value, comp);
        RefreshFactionMenu(comp.Faction);
    }

    public void SetJob(EntityUid uid, ProtoId<MedievalFactionPrototype> faction, string job, string jobPrefix = "")
    {
        var comp = EnsureComp<MedievalFactionMemberComponent>(uid);
        var oldFaction = comp.Faction;

        if (!EnsureFactionDataContainer(out var container))
            return;
        if (!TryGetFactionMemberData(comp.MemberID, out var data))
            return;

        data.Group = FactionMemberGroup.None;
        data.Job = job;
        data.JobPrefix = jobPrefix;
        data.Faction = faction;
        comp.Faction = faction;
        if (oldFaction != faction)
        {
            comp.MenuAccess = FactionMenuAccess.None;
            comp.Priority = 1;
            comp.ActingHead = false;
            _action.RemoveAction(uid, comp.ActingHeadAction);
            comp.ActingHeadAction = null;
        }

        if (Proto.TryIndex(oldFaction, out var factProto) && factProto.WantedText != null && !factProto.AllowHeadhunt)
            comp.Wanted = new(oldFaction, factProto.WantedText);

        container.Value.Comp.CachedMembers.GetOrNew(oldFaction).Remove(comp.MemberID);
        container.Value.Comp.CachedMembers.GetOrNew(faction).Add(comp.MemberID, data);
        Dirty(uid, comp);
        RefreshFactionMenu(faction);
        RefreshFactionMenu(oldFaction);
    }

    public void RefreshFactionMenu(ProtoId<MedievalFactionPrototype> proto)
    {
        Dictionary<int, FactionMemberData> dict = new();

        if (!EnsureFactionDataContainer(out var container))
            return;

        dict = container.Value.Comp.CachedMembers.GetOrNew(proto);
        var list = dict.ToList();
        list.Sort((x, y) =>
        {
            if (!GetFactionMemberById(x.Key, out var xEnt) || !TryComp<MedievalFactionMemberComponent>(xEnt, out var xFriends))
                return 1;
            if (!GetFactionMemberById(y.Key, out var yEnt) || !TryComp<MedievalFactionMemberComponent>(yEnt, out var yFriends))
                return -1;

            return yFriends.Priority.CompareTo(xFriends.Priority);
        });

        var headQuery = EntityQueryEnumerator<FactionDataContainerComponent>();
        while (headQuery.MoveNext(out var uid, out var data))
        {
            if (data.CachedMembers.TryGetValue(proto, out _))
                data.CachedMembers[proto] = list.ToDictionary();
            else
                data.CachedMembers.Add(proto, list.ToDictionary());
            Dirty(uid, data);
        }
    }

    public void UpdateGoals(Entity<FactionDataContainerComponent> cont)
    {
        var changed = false;
        foreach (var item in cont.Comp.Goals)
        {
            foreach (var goal in item.Value)
            {
                if (goal.Completed)
                {
                    DeliverGoalRewards(cont, item.Key, goal);
                    continue;
                }
                if (!goal.Active)
                {
                    changed = true;
                    goal.Active = true;
                    goal.Completer.Activate(EntityManager);
                    if (cont.Comp.CachedMembers.TryGetValue(item.Key, out var factionMembers))
                    {
                        var goalName = Loc.GetString(Proto.Index(goal.GoalProto).Name);
                        foreach (var member in factionMembers)
                        {
                            if (GetFactionMemberById(member.Key, out var memberUid) && memberUid != null &&
                                _sharedPlayerManager.TryGetSessionByEntity(memberUid.Value, out _))
                                _popup.PopupEntity(Loc.GetString("faction-goal-stage-started", ("goal", goalName)), memberUid.Value, memberUid.Value);
                        }
                    }
                }
                if (goal.Completer is FactionReliefGoal mission)
                    changed |= EntityManager.System<LastBellsSystem>().UpdateAssignment(item.Key, goal, mission);
                var progress = goal.Completer.GetCompletion(EntityManager);
                var canReissue = goal.Completer is FactionFieldGoal field && field.Targets.Count == 0;
                changed |= goal.Progress != progress || goal.CanRequestFieldKit != canReissue;
                goal.Progress = progress;
                goal.CanRequestFieldKit = canReissue;
                if (goal.Progress >= 1f)
                {
                    changed = true;
                    goal.Progress = 1f;
                    goal.Completed = true;
                    if (goal.Campaign is { } campaign)
                        EntityManager.System<LastBellsSystem>().CompleteCampaign(item.Key, campaign, item.Value);
                    goal.Active = false;
                    goal.CanRequestFieldKit = false;
                    goal.RouteDestinations.Clear();
                    if (cont.Comp.CachedMembers.TryGetValue(item.Key, out var factionMembers))
                    {
                        var goalName = Loc.GetString(Proto.Index(goal.GoalProto).Name);
                        foreach (var member in factionMembers)
                        {
                            if (GetFactionMemberById(member.Key, out var memberUid) && memberUid != null &&
                                _sharedPlayerManager.TryGetSessionByEntity(memberUid.Value, out _))
                                _popup.PopupEntity(Loc.GetString("faction-goal-stage-completed", ("goal", goalName)), memberUid.Value, memberUid.Value);
                        }
                    }
                    DeliverGoalRewards(cont, item.Key, goal);
                    continue;
                }
                break;
            }
        }

        if (changed)
            Dirty(cont);
    }

    public bool EnsureFactionDataContainer([NotNullWhen(true)] out Entity<FactionDataContainerComponent>? ent)
    {
        ent = null;
        var query = EntityQueryEnumerator<FactionDataContainerComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            ent = (uid, comp);
            return true;
        }
        var ensureQuery = EntityQueryEnumerator<BecomesStationComponent>();
        while (ensureQuery.MoveNext(out var uid, out var comp))
        {
            var data = EnsureComp<FactionDataContainerComponent>(uid);
            ent = (uid, data);
            return true;
        }

        return false;
    }
}

[RegisterComponent]
public sealed partial class LegionMerchantBeltComponent : Component;
