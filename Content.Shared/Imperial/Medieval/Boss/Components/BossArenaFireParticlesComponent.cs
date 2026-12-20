using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Boss;

/// <summary>
/// Purely cosmetic fire particles floating over the arena.
/// The actual particles are rendered locally on the client.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class BossArenaFireParticlesComponent : Component
{
    /// <summary>
    /// Radius of the arena area covered by particles, in tiles.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Radius = 13f;

    /// <summary>
    /// Number of glowing ember particles.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int Count = 110;

    /// <summary>
    /// Multiplier for particle movement speed.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Speed = 1f;

    /// <summary>
    /// Multiplier for particle sizes.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Size = 1f;

    /// <summary>
    /// Half-size of the square flame wall ring around the arena, in tiles.
    /// Zero disables the flame curtain.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float WallRadius = 0f;

    /// <summary>
    /// Number of flame clusters distributed along the arena wall perimeter.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int WallFlameCount = 96;

    /// <summary>
    /// Height multiplier for the flames rising from the arena walls.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float WallHeight = 1f;
}
