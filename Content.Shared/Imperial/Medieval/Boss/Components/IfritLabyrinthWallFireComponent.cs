using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Boss;

/// <summary>
/// Marks a labyrinth wall that should render living fire over its sprite.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class IfritLabyrinthWallFireComponent : Component
{
    [DataField]
    public float Size = 1.35f;
}
