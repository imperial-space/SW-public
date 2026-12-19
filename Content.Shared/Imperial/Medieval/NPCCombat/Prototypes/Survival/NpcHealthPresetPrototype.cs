using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;

/// <summary>Combat health (additional critical-to-death health is a future component setting).</summary>
[Prototype("npcHealthPreset")]
public sealed partial class NpcHealthPresetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float Health;
}
