using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;

/// <summary>Maximum NPC poise threshold before individual overrides.</summary>
[Prototype("npcPoisePreset")]
public sealed partial class NpcPoisePresetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public int Threshold;
}
