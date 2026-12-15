using System.Collections.Generic;
using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.EventShop;

/// <summary>
/// Universal event-scoped shop component with fixed catalog prices, category filtering,
/// optional currency/trophy turn-in progression, and zero open-market offers or withdrawal.
/// </summary>
[RegisterComponent]
public sealed partial class EventShopComponent : Component
{
    [DataField(required: true)]
    public ProtoId<EventShopCatalogPrototype> Catalog;

    [DataField]
    public int Balance;

    [DataField]
    public EntityUid? AccountOwner;

    [DataField]
    public bool OwnerOnly = true;

    [DataField]
    public EntityWhitelist? UserWhitelist;

    [DataField]
    public string? AccessDeniedLocId;

    [DataField]
    public string TitleLocId = "event-shop-ui-window-title";

    [DataField]
    public List<EventShopCurrencyExchange> CurrencyExchanges = new();

    [DataField]
    public List<EventShopSellEntry> SellEntries = new();

    [DataField]
    public SoundSpecifier BuySuccessSound = new SoundPathSpecifier("/Audio/Effects/kaching.ogg");

    [DataField]
    public SoundSpecifier FailSound = new SoundPathSpecifier("/Audio/Effects/Cargo/buzz_two.ogg");
}

[DataDefinition]
public sealed partial class EventShopCurrencyExchange
{
    [DataField(required: true)]
    public string Currency = "Revent";

    [DataField]
    public string? StackType = "MedievalRevent";

    [DataField(required: true)]
    public int RatePerPoint = 20;
}

[DataDefinition]
public sealed partial class EventShopSellEntry
{
    [DataField]
    public EntProtoId? Prototype;

    [DataField]
    public EntityWhitelist? Whitelist;

    [DataField(required: true)]
    public int Reward;

    [DataField]
    public bool ConsumeItem = true;
}
