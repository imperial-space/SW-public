namespace Content.Client.Imperial.Medieval.Lycantropy;

[RegisterComponent]
public sealed partial class LycantropyActionOrderComponent : Component
{
    public List<SavedActionSlot> HumanActions = new();
    public List<string> WerewolfActionProtos = new();
    public List<string> GiftWolfActionProtos = new();
}

public readonly record struct SavedActionSlot(EntityUid Entity, string? PrototypeId);
