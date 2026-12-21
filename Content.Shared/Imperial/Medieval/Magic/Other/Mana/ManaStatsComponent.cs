using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Magic.Mana;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ManaStatsComponent : Component
{
    [AutoNetworkedField] public float MaxMana;
    [AutoNetworkedField] public float EffectiveRegen;
    [AutoNetworkedField] public float SelfManaConsumption;
    [AutoNetworkedField] public float ExternalManaConsumption;

    // Per-unit equipment deviation, for contextual examination.
    [AutoNetworkedField] public float EquipmentRegenScale;
    [AutoNetworkedField] public float EquipmentCapacityScale;
}
