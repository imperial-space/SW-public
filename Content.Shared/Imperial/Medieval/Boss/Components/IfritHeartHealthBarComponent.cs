using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Boss;

/// <summary>
/// Separate health bar component for the ifrit labyrinth heart. Kept independent from the generic
/// BossHealthBar component so heart-specific sync and UI logic cannot affect regular bosses.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class IfritHeartHealthBarComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Active = true;

    [DataField, AutoNetworkedField]
    public bool Visible = true;

    [DataField, AutoNetworkedField]
    public float CurrentHp = 100f;

    [DataField, AutoNetworkedField]
    public float MaxHp = 100f;

    [DataField, AutoNetworkedField]
    public Color Color = Color.FromHex("#ff5a1a");

    [DataField, AutoNetworkedField]
    public float ShowRange = 50f;
}
