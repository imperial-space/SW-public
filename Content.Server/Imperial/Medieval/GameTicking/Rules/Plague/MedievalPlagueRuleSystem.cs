using System.Linq;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Rules;
using Content.Server.Imperial.Medieval.Plague;
using Content.Server.Spawners.Components;
using Content.Shared.GameTicking.Components;
using Content.Shared.Imperial.Medieval.Plague;
using Robust.Server.GameObjects;
using Robust.Shared.Random;

namespace Content.Server.Imperial.Medieval.GameTicking.Rules;

public sealed class MedievalPlagueRuleSystem : GameRuleSystem<MedievalPlagueRuleComponent>
{
    [Dependency] private readonly AntagSelectionSystem _antagSelection = default!;
    [Dependency] private readonly MedievalPlagueSystem _plague = default!;
    [Dependency] private readonly TransformSystem _transform = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RulePlayerSpawningEvent>(OnPlayerSpawning, before: [typeof(AntagSelectionSystem)]);
    }

    private void OnPlayerSpawning(RulePlayerSpawningEvent args)
    {
        var rules = QueryActiveRules();
        while (rules.MoveNext(out var uid, out _, out var component, out _))
        {
            if (TryComp<AntagSelectionComponent>(uid, out var selection))
                component.TargetGhostCount = _antagSelection.GetTargetAntagCount((uid, selection),
                    _antagSelection.GetTotalPlayerCount(args.PlayerPool));
        }
    }

    protected override void ActiveTick(EntityUid uid, MedievalPlagueRuleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, component, gameRule, frameTime);

        if (component.SentGhosts)
            return;

        var targets = EntityManager.AllEntities<SpawnPointComponent>().ToList();
        if (targets.Count == 0)
            return;

        var entities = EntityManager.AllEntities<MedievalPlagueGhostComponent>();

        foreach (var item in entities.ToList())
            _transform.SetCoordinates(item.Owner, Transform(_random.Pick(targets).Owner).Coordinates);

        if (TryComp<AntagSelectionComponent>(uid, out var selection))
        {
            for (var i = selection.AssignedMinds.Count; i < component.TargetGhostCount; i++)
                Spawn(component.GhostRolePrototype, Transform(_random.Pick(targets).Owner).Coordinates);
        }

        component.SentGhosts = true;
    }

    protected override void AppendRoundEndText(EntityUid uid, MedievalPlagueRuleComponent component, GameRuleComponent gameRule, ref RoundEndTextAppendEvent args)
    {
        base.AppendRoundEndText(uid, component, gameRule, ref args);

        var stats = _plague.GetData();

        args.AddLine(Loc.GetString("medieval-plague-round-end-infected-count", ("count", stats.Infected)));
        args.AddLine(Loc.GetString("medieval-plague-round-end-plague-tier", ("tier", stats.Tier)));
        args.AddLine(Loc.GetString("medieval-plague-round-end-symptoms-count", ("count", stats.Symptoms)));
    }
}
