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
        SubscribeLocalEvent<DebugCombatSkillComponent, CombatSkillSequenceOptionsEvent>(OnOptions);
        SubscribeLocalEvent<DebugCombatSkillComponent, CombatSkillUseEvent>(OnUse);
    }

    // Система запрашивает настройки у самого действия. Поэтому DebugCombatSkill указывается
    // в прототипе действия, а на оружии хранится ссылка на него.
    private void OnOptions(Entity<DebugCombatSkillComponent> ent, ref CombatSkillSequenceOptionsEvent args)
    {
        args.Options = ent.Comp.GetSequenceOptions();
    }

    private void OnUse(Entity<DebugCombatSkillComponent> ent, ref CombatSkillUseEvent args)
    {
        // TryPrepare проверяет условия без списания ресурсов. До вызова TryActivate проверьте
        // все условия своего навыка. При успехе TryActivate списывает ресурсы и учитывает активацию.
        if (args.Handled || !_sequences.TryPrepare(args, out var activation) || !_sequences.TryActivate(activation, args))
            return;

        // Пример выводит номер слота в журнал клиента один раз, даже при повторном предсказании.
        // В собственном навыке замените вывод в журнал на нужный эффект.
        if (_net.IsClient && _timing.IsFirstTimePredicted)
            Log.Info($"skill {args.Slot} test");
    }
}
