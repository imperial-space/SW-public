using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Состояние активного боя с фазовым боссом.
/// </summary>
[RegisterComponent, Access(typeof(BossPhaseEncounterSystem))]
public sealed partial class BossPhaseEncounterComponent : Component
{
    [ViewVariables]
    public BossPhaseEncounterPrototype Prototype = default!;

    [ViewVariables]
    public int PhaseIndex = -1;

    [ViewVariables]
    public EntityUid? CurrentMob;

    [ViewVariables]
    public EntityUid? Arena;

    [ViewVariables]
    public EntityUid? StartEffect;

    [ViewVariables]
    public EntityUid? MusicStream;

    [ViewVariables]
    public EntProtoId? UsedItemPrototype;

    [ViewVariables]
    public EntProtoId? ReturnItemPrototype;

    [ViewVariables]
    public MapCoordinates ReturnMapCoordinates;

    [ViewVariables]
    public MapCoordinates Center;

    [ViewVariables]
    public readonly HashSet<EntityUid> Participants = new();

    [ViewVariables]
    public TimeSpan? NextPhaseTime;

    [ViewVariables]
    public TimeSpan? WipeDeadline;

    [ViewVariables]
    public bool Finished;
}
