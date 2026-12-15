using System;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.EventShop;

[Serializable, NetSerializable]
public enum EventShopUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public sealed class EventShopBoundUserInterfaceState : BoundUserInterfaceState
{
    public readonly ProtoId<EventShopCatalogPrototype> Catalog;
    public readonly int Balance;
    public readonly string TitleLocId;
    public readonly bool CanBuy;

    public EventShopBoundUserInterfaceState(
        ProtoId<EventShopCatalogPrototype> catalog,
        int balance,
        string titleLocId,
        bool canBuy)
    {
        Catalog = catalog;
        Balance = balance;
        TitleLocId = titleLocId;
        CanBuy = canBuy;
    }
}

[Serializable, NetSerializable]
public sealed class EventShopBuyMessage : BoundUserInterfaceMessage
{
    public readonly string CategoryId;
    public readonly int ItemIndex;

    public EventShopBuyMessage(string categoryId, int itemIndex)
    {
        CategoryId = categoryId;
        ItemIndex = itemIndex;
    }
}
