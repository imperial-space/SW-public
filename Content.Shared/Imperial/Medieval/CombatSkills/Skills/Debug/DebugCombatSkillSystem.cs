using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

public sealed class DebugCombatSkillSystem : EntitySystem
{
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly CombatSkillSequenceSystem _sequences = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<DebugCombatSkillComponent, CombatSkillUseEvent>(OnUse);
    }

    private void OnUse(Entity<DebugCombatSkillComponent> ent, ref CombatSkillUseEvent args)
    {
        if (args.Handled || !_sequences.TryPrepare(args, out var activation) || !_sequences.TryActivate(activation, args))
            return;
        if (_net.IsClient && _timing.IsFirstTimePredicted)
            Log.Info($"skill {args.Slot} test");
    }
}
