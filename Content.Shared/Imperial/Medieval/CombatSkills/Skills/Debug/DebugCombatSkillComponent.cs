using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

/// <summary>Marker for the two debug actions; all timing and costs are configured in Core.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class DebugCombatSkillComponent : Component;
