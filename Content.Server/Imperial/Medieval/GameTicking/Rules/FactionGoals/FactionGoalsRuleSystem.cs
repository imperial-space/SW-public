using Content.Shared.GameTicking.Components;
using Content.Shared.Imperial.Medieval.Construction;
using Content.Shared.Mobs;
using Content.Server.GameTicking.Rules;
using Content.Server.GameTicking;
using System.Linq;
using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Server.Imperial.Medieval.Factions.Components;
using Content.Server.Imperial.Medieval.Factions;
using Content.Server.Imperial.Medieval.Farmer;
using Robust.Shared.Utility;
using Content.Shared.Imperial.Medieval.Factions;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Player;
using Content.Shared.Mobs.Systems;

namespace Content.Server.Imperial.Medieval.GameTicking.Rules;

public sealed class FactionGoalsRuleSystem : GameRuleSystem<FactionGoalsRuleComponent>
{
    [Dependency] private readonly MedievalFactionsSystem _factions = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private TimeSpan _nextGoalUpdate = TimeSpan.Zero;
    private readonly Dictionary<ProtoId<FactionGoalsPackPrototype>, int> _previousRoutes = new();

    private int RollRoute(ProtoId<FactionGoalsPackPrototype> id, int count)
    {
        // Persist only the preceding offer during the lifetime of the server.
        var skip = _previousRoutes.TryGetValue(id, out var previous) && previous < count && count > 1;
        var index = _random.Next(skip ? count - 1 : count);
        if (skip && index >= previous)
            index++;
        _previousRoutes[id] = index;
        return index;
    }

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalFactionMemberComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<KillGoalTargetComponent, DamageChangedEvent>(OnTargetDamage);
        SubscribeLocalEvent<KillGoalTargetComponent, MobStateChangedEvent>(OnTargetMobStateChanged);
        SubscribeNetworkEvent<SelectFactionGoalPackEvent>(OnSelectGoalPack);
        SubscribeLocalEvent<MedievalFactionMemberComponent, UserAfterHarvestEvent>(OnHarvest);
        SubscribeLocalEvent<MedievalFactionMemberComponent, VillageStockadeBuiltEvent>(OnStockadeBuilt);
    }

    protected override void Started(EntityUid uid, FactionGoalsRuleComponent component,
        GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        TryInitializeGoals(component);
    }

    private void TryInitializeGoals(FactionGoalsRuleComponent comp)
    {
        if (comp.GoalsInitialized)
            return;
        if (!_factions.EnsureFactionDataContainer(out var data))
            return;

        foreach (var item in comp.Goals)
        {
            if (item.Value.Count == 0)
                continue;
            foreach (var id in item.Value)
            {
                var pack = _proto.Index(id);
                if (pack.Routes.Count > 0 && !data.Value.Comp.CampaignRoutes.ContainsKey(id))
                    data.Value.Comp.CampaignRoutes[id] = RollRoute(id, pack.Routes.Count);
            }

            if (comp.LeaderChoiceFactions.Contains(item.Key))
            {
                data.Value.Comp.GoalChoices[item.Key] = new(item.Value);
                continue;
            }
            SetPack(data.Value.Comp, item.Key, _proto.Index(_random.Pick(item.Value)));
        }
        comp.GoalsInitialized = true;
        Dirty(data.Value);
    }

    private void OnSelectGoalPack(SelectFactionGoalPackEvent ev, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } uid ||
            !TryComp<MedievalFactionMemberComponent>(uid, out var member) || member.EffectiveMenuAccess != FactionMenuAccess.Full ||
            !_factions.TryGetActiveFactionMember(uid) ||
            !_factions.TryGetFactionDataContainer(out var data) ||
            !data.Value.Comp.GoalChoices.TryGetValue(member.Faction, out var choices) || !choices.Contains(ev.Pack) ||
            data.Value.Comp.Goals.ContainsKey(member.Faction))
            return;

        SetPack(data.Value.Comp, member.Faction, _proto.Index(ev.Pack));
        data.Value.Comp.GoalChoices.Remove(member.Faction);
        _factions.UpdateGoals(data.Value);
        Dirty(data.Value);
    }

    internal void SetPack(FactionDataContainerComponent container, ProtoId<Content.Shared.Imperial.Medieval.Factions.Prototypes.MedievalFactionPrototype> faction, FactionGoalsPackPrototype pack)
    {
        if (container.Goals.ContainsKey(faction))
            return;

        var stages = pack.Resolve(container.CampaignRoutes.GetValueOrDefault(pack.ID));
        var goals = new List<FactionGoalData>();
        container.Goals[faction] = goals;
        foreach (var stage in stages)
        {
            var goal = new FactionGoalData(_proto.Index(stage.Id), EntityManager) { Bonus = stage.Bonus };
            if (stage.Rewards is { } rewards)
                goal.Rewards = new(rewards);
            if (stage.Bonus is { Description.Length: > 0 } bonus)
                goal.Desctiption += "\n" + Loc.GetString(bonus.Description);
            goals.Add(goal);
        }

        if (goals.Count > pack.Goals.Count)
        {
            goals[^1].Campaign = pack;
            goals[^1].Desctiption += "\n" + pack.Benefit();
        }

        if (goals.FirstOrDefault() is { } first)
        {
            first.Active = true;
            first.Completer.Activate(EntityManager);
        }
    }

    private void OnMobStateChanged(EntityUid uid, MedievalFactionMemberComponent comp, ref MobStateChangedEvent args)
    {
        if (!_factions.TryGetFactionDataContainer(out var data))
            return;
        if (args.NewMobState != MobState.Dead)
            return;

        data.Value.Comp.Deaths.GetOrNew(comp.Faction);
        data.Value.Comp.Deaths[comp.Faction]++;
    }

    private void OnTargetDamage(EntityUid uid, KillGoalTargetComponent comp, DamageChangedEvent args)
    {
        if (!args.DamageIncreased)
            return;

        if (TryComp<MedievalFactionMemberComponent>(args.Origin, out var member))
            comp.LastHitFaction = member.Faction;
    }

    private void OnTargetMobStateChanged(EntityUid uid, KillGoalTargetComponent comp, ref MobStateChangedEvent args)
    {
        if (!_factions.TryGetFactionDataContainer(out var data))
            return;

        if (args.NewMobState != MobState.Dead)
            return;

        if (comp.LastHitFaction == null)
            return;

        var kills = data.Value.Comp.MobKills.GetOrNew(comp.LastHitFaction.Value);
        if (!kills.ContainsKey(comp.TargetId))
            kills[comp.TargetId] = 0;

        kills[comp.TargetId]++;
        _factions.UpdateGoals(data.Value);
    }

    protected override void AppendRoundEndText(EntityUid uid,
        FactionGoalsRuleComponent component,
        GameRuleComponent gameRule,
        ref RoundEndTextAppendEvent args)
    {
        base.AppendRoundEndText(uid, component, gameRule, ref args);

        if (!_factions.TryGetFactionDataContainer(out var data))
            return;

        var container = data.Value.Comp;

        foreach (var item in container.Goals)
        {
            var proto = _proto.Index(item.Key);
            args.AddLine(Loc.GetString("faction-goal-round-end-header", ("faction", proto.Name)));

            foreach (var goal in item.Value)
            {
                var completion = goal.Progress;
                var goalProto = _proto.Index(goal.GoalProto);

                args.AddLine(Loc.GetString("faction-goal-round-end-text",
                    ("goal", Loc.GetString(goalProto.Name)),
                    ("color", completion >= 1f ? "green" : "crimson"),
                    ("completion", $"{completion * 100f:0.00}%")));
            }
        }
    }

    private void OnHarvest(EntityUid uid, MedievalFactionMemberComponent member, ref UserAfterHarvestEvent args)
    {
        if (member.Faction == "Village")
            RecordAction(uid, "VillageHarvest");
    }

    private void OnStockadeBuilt(EntityUid uid, MedievalFactionMemberComponent member, ref VillageStockadeBuiltEvent args)
    {
        if (member.Faction == "Village")
            RecordAction(uid, "VillageStockadeBuilt");
    }

    public void RecordAction(EntityUid user, string action)
    {
        if (!TryComp<MedievalFactionMemberComponent>(user, out var member) ||
            !_factions.TryGetFactionDataContainer(out var data))
            return;
        var counts = data.Value.Comp.MobKills.GetOrNew(member.Faction);
        counts[action] = counts.GetValueOrDefault(action) + 1;
        _factions.UpdateGoals(data.Value);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_nextGoalUpdate > _timing.CurTime)
            return;

        _nextGoalUpdate = _timing.CurTime + TimeSpan.FromSeconds(3);

        var rules = AllEntityQuery<FactionGoalsRuleComponent, ActiveGameRuleComponent>();
        while (rules.MoveNext(out _, out var rule, out _))
        {
            TryInitializeGoals(rule);
            if (GameTicker.RunLevel != GameRunLevel.InRound || !_factions.TryGetFactionDataContainer(out var container))
                continue;

            foreach (var (faction, choices) in container.Value.Comp.GoalChoices.ToArray())
            {
                if (choices.Count == 0 || !rule.LeaderChoiceFactions.Contains(faction))
                    continue;

                // Late arrivals should get a full choice window even on an otherwise empty faction.
                if (!rule.ChoiceDeadlines.TryGetValue(faction, out var deadline))
                {
                    if (_factions.GetActiveFactionMembers(faction).Any(member => member.Comp.EffectiveMenuAccess == FactionMenuAccess.Full))
                        rule.ChoiceDeadlines[faction] = _timing.CurTime + TimeSpan.FromMinutes(15);
                    continue;
                }

                if (_timing.CurTime < deadline)
                    continue;

                SetPack(container.Value.Comp, faction, _proto.Index(_random.Pick(choices)));
                container.Value.Comp.GoalChoices.Remove(faction);
                rule.ChoiceDeadlines.Remove(faction);
                Dirty(container.Value);
            }
        }

        if (_factions.EnsureFactionDataContainer(out var data))
            _factions.UpdateGoals(data.Value);
    }
}
