using Content.Server.NPC.Systems;
using Content.Shared.Actions.Components;
using Robust.Shared.Prototypes;

namespace Content.Server.NPC.Components;

[RegisterComponent, Access(typeof(NPCMultiActionOnTargetSystem))]
public sealed partial class NPCMultiActionOnTargetComponent : Component
{
    [DataField]
    public string TargetKey = "Target";

    [DataField]
    public string TargetsKey = "Targets";

    [DataField]
    public int MaxTargets = 3;

    [DataField]
    public bool PerTargetCooldown = true;

    [DataField(required: true)]
    public List<NpcActionEntry> Actions = new();

    [DataField]
    public int MaxActionsPerTick = 1;

    [DataField]
    public TimeSpan DelayBetweenActions = TimeSpan.FromSeconds(1);

    /// <summary>
    /// UtilityQuery prototype used to gather targets when the blackboard array goes stale.
    /// </summary>
    [DataField]
    public string GatherProto = "NearbyMeleeTargets";

    /// <summary>
    /// How often to re-run the utility query and refresh Targets/Target in the blackboard.
    /// </summary>
    [DataField]
    public float RefreshInterval = 1f;

    [ViewVariables]
    public TimeSpan NextRefresh = TimeSpan.Zero;

    [ViewVariables]
    public Dictionary<int, NpcActionState> ActionStates = new();

    [ViewVariables]
    public Dictionary<(EntityUid Target, int ActionIndex), NpcActionState> TargetActionStates = new();

    [ViewVariables]
    public List<int> SortedActionIndices = new();

    [ViewVariables]
    public TimeSpan NextActionAllowed = TimeSpan.Zero;
}

[DataDefinition]
public sealed partial class NpcActionEntry
{
    [DataField(required: true)]
    public EntProtoId<TargetActionComponent> ActionId;

    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(5);

    [DataField]
    public TimeSpan CooldownAfterFailedUse = TimeSpan.FromSeconds(1);

    [DataField]
    public TimeSpan InitialDelay = TimeSpan.Zero;

    [DataField]
    public int Priority = 0;

    [DataField]
    public bool FireAtAllTargets = false;
}

public sealed class NpcActionState
{
    public EntityUid? ActionEnt;
    public TimeSpan NextUse;
    public bool Disabled;
}