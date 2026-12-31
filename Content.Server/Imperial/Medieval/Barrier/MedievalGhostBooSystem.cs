using Content.Shared.Popups;
using Content.Shared.MedievalBoo.Events;
using Content.Shared.MedievalGhost.Components;
using Robust.Shared.Network;
using Content.Shared.Actions;
using Content.Server.MagicBarrier.Components;
using Content.Server.SpikeTrap.Components;
using Content.Server.Imperial.Medieval.GameTicking.Rules;
using Content.Shared.Imperial.Medieval.GameTicking.Rules;
using Robust.Shared.Prototypes;

namespace Content.Server.MedievalGhost;
public sealed partial class MedievalGhostBooSystem : EntitySystem
{
    private static readonly EntProtoId MedievalGhostBooActionId = "MedievalGhostBooAction";

    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedActionsSystem _actionsSystem = default!;
    [Dependency] private readonly INetManager _netMan = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MedievalGhostBooEvent>(OnBoo);
        SubscribeLocalEvent<MedievalBooComponent, ComponentStartup>(OnStart);
    }
    private void OnStart(EntityUid uid, MedievalBooComponent component, ComponentStartup args)
    {
        _actionsSystem.AddAction(uid, MedievalGhostBooActionId, uid);
    }
    private void OnBoo(MedievalGhostBooEvent args)
    {
        if (args.Handled)
            return;
        bool played = false;
        args.Handled = true;
        var xform = Transform(args.Performer);
        var coords = xform.Coordinates;
        Spawn("MedievalGhostWind", coords);
        foreach (var barrier in EntityQuery<RoundStatCounterRuleComponent>())
        {
            barrier.GhostBoo++;
        }
        foreach (var uid in _lookup.GetEntitiesInRange(coords, 5.5f, flags: LookupFlags.Dynamic))
        {
            if (!played && _netMan.IsServer)
            {
                _popup.PopupEntity("Вы колышите воздух", args.Performer, args.Performer, PopupType.Large);
                played = true;
            }
            if (uid != args.Performer)
            {
                _popup.PopupEntity("Вы чувствуете дуновение ветра", uid, uid, PopupType.LargeCaution);
                if (HasComp<AffectRoundStatsComponent>(uid))
                {
                    foreach (var barrier in EntityQuery<RoundStatCounterRuleComponent>())
                    {
                        barrier.GhostBooPlayers++;
                    }
                }
            }
        }

    }
}
