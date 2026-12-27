using Content.Server.Imperial.Medieval.GameTicking.Rules;
using Content.Shared.Coordinates.Helpers;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Boss;
using Content.Shared.Imperial.Medieval.Construction;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.Engineering;

[RegisterComponent]
public sealed partial class MedievalFortificationKitComponent : Component
{
    [DataField(required: true)] public EntProtoId Prototype;
    [DataField] public float BuildTime = 9f;
    [DataField] public string GoalAction = "LegionFortificationBuilt";
    public bool Building;
}

public sealed class MedievalFortificationSystem : EntitySystem
{
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly FactionGoalsRuleSystem _goals = default!;
    [Dependency] private readonly SharedBossArenaRulesSystem _arenaRules = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<MedievalFortificationKitComponent, AfterInteractEvent>(OnBuild);
    }

    private async void OnBuild(EntityUid uid, MedievalFortificationKitComponent kit, AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || kit.Building || !TryGetBuildTile(args.ClickLocation, out _))
            return;

        var check = new BeforeSpawnAfterInteractEvent(args.User);
        RaiseLocalEvent(uid, ref check);
        if (check.Cancelled)
            return;

        args.Handled = true;
        kit.Building = true;
        try
        {
            var speed = new GetConstructionSpeedModifiersEvent(1f);
            RaiseLocalEvent(args.User, ref speed);
            var action = new DoAfterArgs(EntityManager, args.User, kit.BuildTime * speed.Modifier, new AwaitedDoAfterEvent(), null)
            {
                BreakOnMove = true,
                NeedHand = true,
            };
            if (await _doAfter.WaitDoAfter(action) != DoAfterStatus.Finished ||
                TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
                !_hands.IsHolding(args.User, uid) || !TryGetBuildTile(args.ClickLocation, out var destination))
                return;

            Spawn(kit.Prototype, destination);
            QueueDel(uid);
            _goals.RecordAction(args.User, kit.GoalAction);
        }
        finally
        {
            kit.Building = false;
        }
    }

    private bool TryGetBuildTile(EntityCoordinates coordinates, out EntityCoordinates destination)
    {
        destination = default;
        if (_arenaRules.RuleDenied(coordinates, BossArenaRule.Building) ||
            _transform.GetGrid(coordinates) is not { } uid || !TryComp<MapGridComponent>(uid, out var grid) ||
            !_map.TryGetTileRef(uid, grid, coordinates, out var tile) || tile.Tile.IsEmpty ||
            _turf.IsTileBlocked(tile, CollisionGroup.MobMask))
            return false;

        destination = coordinates.SnapToGrid(grid);
        return true;
    }
}
