using System.Collections.Generic;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Telepathy;

[Prototype("medievalTelepathyChannel")]
public sealed partial class MedievalTelepathyChannelPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public List<string> Prefixes = new();

    [DataField(required: true)]
    public LocId ChannelName = string.Empty;

    [DataField]
    public Color ChatColor = Color.FromHex("#A060E8");

    [DataField]
    public bool Anonymous;

    [DataField]
    public LocId WrapMessage = "medieval-telepathy-wrap-message";

    [DataField]
    public LocId AnonymousWrapMessage = "medieval-telepathy-wrap-message-anonymous";
}
