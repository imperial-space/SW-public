namespace Content.Shared.Imperial.Medieval.Magic.Mana;

public readonly record struct ManaSource(EntityUid Entity, string EffectId);

public readonly record struct ManaModifiers(
    float Regen = 1f, float Capacity = 1f, float EquipmentRegen = 1f,
    float EquipmentCapacity = 1f, float OverallRegen = 1f)
{
    public static ManaModifiers Neutral => new(1f, 1f, 1f, 1f, 1f);

    public ManaModifiers Stack(ManaModifiers other) => new(
        ManaMath.Stack(Regen, other.Regen),
        ManaMath.Stack(Capacity, other.Capacity),
        ManaMath.Stack(EquipmentRegen, other.EquipmentRegen),
        ManaMath.Stack(EquipmentCapacity, other.EquipmentCapacity),
        ManaMath.Stack(OverallRegen, other.OverallRegen));

    public bool Valid
    {
        get
        {
            if (!ManaMath.IsNonNegative(Regen) || !ManaMath.IsNonNegative(Capacity))
                return false;

            if (!ManaMath.IsNonNegative(EquipmentRegen) || !ManaMath.IsNonNegative(EquipmentCapacity))
                return false;

            return ManaMath.IsNonNegative(OverallRegen);
        }
    }
}

public readonly record struct ManaEquipmentModifiers(float Regen, float Capacity);
public readonly record struct ManaConsumption(float PerSecond, bool SelfMaintained);

[RegisterComponent]
public sealed partial class ManaModifierComponent : Component
{
    public float BaseMaxMana;
    public float BaseRegen;
    public ManaModifiers Race = ManaModifiers.Neutral;
    public ManaModifiers Job = ManaModifiers.Neutral;
    public ManaModifiers Permanent = ManaModifiers.Neutral;
    public Dictionary<ManaSource, ManaModifiers> Global = new();
    public Dictionary<ManaSource, ManaEquipmentModifiers> Equipment = new();
    public Dictionary<ManaSource, ManaConsumption> Consumption = new();
    public bool Initialized;
    public bool JobInitialized;
    public bool Suppressed;
}

/// <summary>Reverse index for removing all contributions when a source is deleted.</summary>
[RegisterComponent]
public sealed partial class ManaSourceTrackerComponent : Component
{
    public HashSet<EntityUid> Targets = new();
}

/// <summary>Raised on the source when its maintained effect must stop.</summary>
public sealed class ManaUpkeepFailedEvent(EntityUid target, string effectId) : EntityEventArgs
{
    public EntityUid Target { get; } = target;
    public string EffectId { get; } = effectId;
}
