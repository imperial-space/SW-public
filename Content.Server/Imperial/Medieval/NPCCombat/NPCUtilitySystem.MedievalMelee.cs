using Content.Server.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.Poise;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCUtilitySystem
{
    private NpcTacticsComponent? GetMedievalMeleePriority(NPCBlackboard blackboard, string proto)
    {
        return proto == "NearbyMeleeTargets" &&
               TryComp<NpcTacticsComponent>(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), out var tactics) &&
               tactics.PrioritizeHighPoise ? tactics : null;
    }

    private float MedievalMeleePoisePriority(EntityUid target, NpcTacticsComponent tactics)
    {
        if (!TryComp<PoiseComponent>(target, out var poise))
            return 1f;
        var threshold = Math.Max(0, tactics.PoisePriorityThreshold);
        var aboveThreshold = Math.Max(0f, (float)PoiseSystem.GetEffectivePoiseThreshold(poise) - threshold);
        return Math.Clamp(1f + tactics.PoisePriorityPerPoint * aboveThreshold, 1f,
            Math.Max(1f, tactics.MaximumPoisePriorityMultiplier));
    }
}
