using Robust.Shared.GameStates;
using Robust.Shared.Network;

namespace Content.Shared.Imperial.Medieval.IfritGuardian;

/// <summary>
/// Marks a body taken over by the ifrit. The client renders burning eyes and a small cloud of fire particles around it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class IfritPossessedComponent : Component
{
    /// <summary>
    /// Radius of the cosmetic fire particles around the possessed body, in tiles.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Radius = 1.35f;

    /// <summary>
    /// Number of glowing ember particles orbiting the possessed body.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int Count = 20;

    /// <summary>
    /// Speed multiplier for the fire particles.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Speed = 1f;

    /// <summary>
    /// Size multiplier for the fire particles.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Size = 1f;

    [ViewVariables]
    public NetUserId? OriginalHostUser;

    [ViewVariables]
    public string? OriginalDamageModifierSetId;

    [ViewVariables]
    public bool HadOriginalTemperature;

    [ViewVariables]
    public float OriginalHeatDamageThreshold;

    [ViewVariables]
    public bool HadOriginalMana;

    [ViewVariables]
    public float OriginalMaxMana;

    [ViewVariables]
    public float OriginalMana;

    [ViewVariables]
    public float OriginalManaRegen;

    [ViewVariables]
    public readonly List<EntityUid> GrantedSpellActions = new();
}
