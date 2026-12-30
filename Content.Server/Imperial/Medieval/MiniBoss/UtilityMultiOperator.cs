using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC.Queries;
using Content.Server.NPC.Systems;
using Robust.Shared.Map;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom.Prototype;

namespace Content.Server.NPC.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Like <see cref="UtilityOperator"/>, but writes up to <see cref="MaxTargets"/> targets
/// into the blackboard as <see cref="EntityUid"/>[] (best first) instead of only the single best one.
/// </summary>
public sealed partial class UtilityMultiOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;

    /// <summary>
    /// Blackboard key for the EntityUid[] of targets (best first).
    /// </summary>
    [DataField("key")] public string Key = "Targets";

    /// <summary>
    /// Blackboard key for the single best target (kept so melee/pathfind still work).
    /// </summary>
    [DataField("keyPrimary")]
    public string KeyPrimary = "Target";

    /// <summary>
    /// Blackboard key for the EntityCoordinates of the best target.
    /// </summary>
    [DataField("keyCoordinates")]
    public string KeyCoordinates = "TargetCoordinates";

    [DataField("proto", required: true, customTypeSerializer: typeof(PrototypeIdSerializer<UtilityQueryPrototype>))]
    public string Prototype = string.Empty;

    /// <summary>
    /// Maximum number of targets to write into the blackboard. 0 or negative = all.
    /// </summary>
    [DataField("maxTargets")]
    public int MaxTargets = 3;

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(
        NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        // bestOnly: false — иначе GetEntities оборвётся на первом кандидате
        // с меньшим скором, чем highestScore, и вернёт только одну цель.
        var result = _entManager.System<NPCUtilitySystem>()
            .GetEntities(blackboard, Prototype, bestOnly: false);

        if (result.Entities.Count == 0)
            return (false, new Dictionary<string, object>());

        var limit = MaxTargets <= 0 ? int.MaxValue : MaxTargets;

        var sorted = result.Entities
            .OrderByDescending(kv => kv.Value)
            .Take(limit)
            .Select(kv => kv.Key)
            .ToArray();

        if (sorted.Length == 0)
            return (false, new Dictionary<string, object>());

        var best = sorted[0];

        var effects = new Dictionary<string, object>
        {
            { Key, sorted },
            { KeyPrimary, best },
            { KeyCoordinates, new EntityCoordinates(best, Vector2.Zero) },
        };

        return (true, effects);
    }
}