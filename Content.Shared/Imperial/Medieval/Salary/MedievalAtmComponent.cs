using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Salary;

/// <summary>
/// Stores revents and pays out a requested part of the user's balance.
/// </summary>
[RegisterComponent]
public sealed partial class MedievalAtmComponent : Component
{
    [DataField]
    public EntProtoId Cash = "MedievalRevent";

    [DataField]
    public SoundSpecifier? WithdrawSound;
}
