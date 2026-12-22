using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Magic.Mana;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ManaReservationComponent : Component
{
    [AutoNetworkedField] public Dictionary<EntityUid, float> CastedSpells = new();
}
