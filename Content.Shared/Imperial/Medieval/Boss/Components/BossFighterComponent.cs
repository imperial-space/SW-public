using Robust.Shared.GameStates;

namespace Content.Server.Imperial.Medieval.Boss;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class BossFighterComponent : Component
{
    [DataField, AutoNetworkedField]
    public List<NetEntity?> Bosses = new List<NetEntity?>();

    [DataField, AutoNetworkedField]
    public bool UseEncounterHud;
}
