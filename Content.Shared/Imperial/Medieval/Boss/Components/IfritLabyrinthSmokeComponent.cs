using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Boss;

/// <summary>
/// Networked smoke state for the ifrit labyrinth phase. The client draws dense smoke filling the maze
/// while the server applies asphyxiation damage to players inside it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class IfritLabyrinthSmokeComponent : Component
{
    [AutoNetworkedField]
    public float Progress;

    [AutoNetworkedField]
    public float HalfExtent = 9f;

    [AutoNetworkedField]
    public float FillDuration = 120f;
}
