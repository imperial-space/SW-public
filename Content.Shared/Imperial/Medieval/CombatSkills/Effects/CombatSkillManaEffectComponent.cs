using Content.Shared.Imperial.Medieval.Magic.Mana;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CombatSkillManaEffectComponent : Component
{
    [DataField, AutoNetworkedField] public CombatSkillManaEffect[] Effects = [];
}

[Serializable, NetSerializable]
public enum CombatSkillManaTrigger : byte
{
    WhileHeld,
    WhileActive,
    AfterActivation,
}

[DataDefinition, Serializable, NetSerializable]
public sealed partial class CombatSkillManaEffect
{
    [DataField] public CombatSkillManaTrigger Activation = CombatSkillManaTrigger.WhileHeld;

    // Multipliers use the same neutral values as permanent mana sources.
    [DataField] public float Regen = 1f;
    [DataField] public float Capacity = 1f;
    [DataField] public float EquipmentRegen = 1f;
    [DataField] public float EquipmentCapacity = 1f;
    [DataField] public float OverallRegen = 1f;

    // Consumption is mana per second. Duration is in seconds for AfterActivation.
    [DataField] public float Consumption;
    [DataField] public bool SelfMaintained;
    [DataField] public float Duration = 1f;
    [DataField] public bool CancelOnUnequip;

    public ManaModifiers Modifiers => new(Regen, Capacity, EquipmentRegen, EquipmentCapacity, OverallRegen);

    public bool IsValid()
    {
        if (!Modifiers.Valid || !ManaMath.IsNonNegative(Consumption))
            return false;

        if (Activation != CombatSkillManaTrigger.AfterActivation)
            return true;

        return Duration > 0f && CombatSkillSequenceSettings.ValidSeconds(Duration);
    }
}

/// <summary>Only actions with live timers participate in the expiration query.</summary>
[RegisterComponent]
public sealed partial class CombatSkillManaTimerComponent : Component
{
    public EntityUid User;
    public readonly Dictionary<int, TimeSpan> Deadlines = new();
}
