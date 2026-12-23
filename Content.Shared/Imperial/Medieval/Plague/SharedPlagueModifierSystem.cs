using Content.Shared.Movement.Systems;
using Content.Shared.Imperial.Medieval.Skills;
using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Plague;

public sealed class SharedPlagueModifierSystem : EntitySystem
{
    [Dependency]
    private readonly MovementSpeedModifierSystem _movement = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<MedievalPlagueModifierComponent, RefreshMovementSpeedModifiersEvent>(OnRefresh);
        SubscribeLocalEvent<LoweredSkillsComponent, GetSkillLevelModifiersEvent>(OnSkillModifier);
        SubscribeLocalEvent<MedievalPlagueModifierComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<MedievalPlagueModifierComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<MedievalPlagueModifierComponent, AfterAutoHandleStateEvent>(OnState);
    }

    private void OnSkillModifier(EntityUid uid, LoweredSkillsComponent comp, ref GetSkillLevelModifiersEvent args)
    {
        if (comp.AffectedSkills.Contains(args.Skill)) args.Level = Math.Max(1, args.Level - comp.LoweredBy);
    }

    private void OnRefresh(EntityUid uid, MedievalPlagueModifierComponent comp, RefreshMovementSpeedModifiersEvent args)
        => args.ModifySpeed(comp.Speed, comp.Speed);

    private void OnStartup(EntityUid uid, MedievalPlagueModifierComponent comp, ComponentStartup args)
        => _movement.RefreshMovementSpeedModifiers(uid);

    private void OnState(EntityUid uid, MedievalPlagueModifierComponent comp, ref AfterAutoHandleStateEvent args)
        => _movement.RefreshMovementSpeedModifiers(uid);

    private void OnShutdown(EntityUid uid, MedievalPlagueModifierComponent comp, ComponentShutdown args)
    {
        comp.Speed = 1f;
        _movement.RefreshMovementSpeedModifiers(uid);
    }
}
