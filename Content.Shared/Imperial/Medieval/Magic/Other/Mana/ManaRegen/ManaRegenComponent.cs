using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Magic.ManaRegen;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ManaRegenComponent : Component
{
    // Legacy flat value is converted at the 2.5/s baseline until prototype migration.
    [DataField] public float Regen = 0.5f;
    [DataField, AutoNetworkedField] public float? ManaRegenMultiplier;
    [DataField, AutoNetworkedField] public float MaxManaMultiplier = 1f;
    [DataField] public LocId ManaRegenMessage = "medieval-mana-regen";
    [DataField] public EntityUid? Equipee;

    public float GetRegenMultiplier() => ManaRegenMultiplier ?? Math.Max(0f, 1f + Regen / 2.5f);
}
