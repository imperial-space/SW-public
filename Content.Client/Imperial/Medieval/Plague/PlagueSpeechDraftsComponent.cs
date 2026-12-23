using Content.Shared.Imperial.Medieval.Plague;

namespace Content.Client.Imperial.Medieval.Plague;

[RegisterComponent]
public sealed partial class PlagueSpeechDraftsComponent : Component
{
    [DataField]
    public int MaximumPendingDrafts = 100;

    public Queue<PlagueSpeechBlockedMessage> Rejected = new();
}
