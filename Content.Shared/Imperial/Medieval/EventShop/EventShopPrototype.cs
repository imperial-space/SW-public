using System.Collections.Generic;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.EventShop;

[Prototype("eventShopCatalog")]
public sealed partial class EventShopCatalogPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public string CurrencyNameLocId = "store-currency-display-hunt-point";

    [DataField(required: true)]
    public List<EventShopCategory> Categories = new();
}

[DataDefinition]
public sealed partial class EventShopCategory
{
    [DataField(required: true)]
    public string Id = string.Empty;

    [DataField(required: true)]
    public string Name = string.Empty;

    [DataField(required: true)]
    public List<EventShopEntry> Items = new();
}

[DataDefinition]
public sealed partial class EventShopEntry
{
    [DataField(required: true)]
    public EntProtoId ProductEntity;

    [DataField(required: true)]
    public int Cost;

    [DataField]
    public int Quantity = 1;

    [DataField]
    public string? NameLocId;

    [DataField]
    public string? DescriptionLocId;
}
