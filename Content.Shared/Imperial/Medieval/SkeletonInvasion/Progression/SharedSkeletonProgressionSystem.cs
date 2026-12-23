using Content.Shared.Movement.Systems;
using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.SkeletonInvasion;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class MorbiusRuneComponent : Component
{
    [DataField, AutoNetworkedField]
    public float VisibilityRange = 3f;

    [AutoNetworkedField]
    public TimeSpan HighlightUntil;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class MorbiusStrideComponent : Component
{
    [AutoNetworkedField]
    public float Modifier = 1f;

    [DataField] public float MarchMultiplier = 1.25f;
    [DataField] public float GripMultiplier = 0.5f;
    [DataField] public float BellMultiplier = 0.75f;

    public TimeSpan MarchUntil;
    public TimeSpan BellUntil;
    public TimeSpan GripUntil;
}

public sealed class SharedSkeletonProgressionSystem : EntitySystem
{
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MorbiusStrideComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<MorbiusStrideComponent, AfterAutoHandleStateEvent>(OnState);
        SubscribeLocalEvent<MorbiusStrideComponent, RefreshMovementSpeedModifiersEvent>(OnSpeed);
    }

    private void OnShutdown(Entity<MorbiusStrideComponent> ent, ref ComponentShutdown args)
    {
        ent.Comp.Modifier = 1f;
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnState(Entity<MorbiusStrideComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnSpeed(Entity<MorbiusStrideComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(ent.Comp.Modifier);
    }
}
