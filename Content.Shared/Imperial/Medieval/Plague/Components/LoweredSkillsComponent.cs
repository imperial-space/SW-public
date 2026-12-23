using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Plague;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class LoweredSkillsComponent : Component
{
    [DataField, AutoNetworkedField]
    public int LoweredBy = 1;
    [DataField, AutoNetworkedField]
    public HashSet<string> AffectedSkills = new() { "Strength", "Agility" };
}
