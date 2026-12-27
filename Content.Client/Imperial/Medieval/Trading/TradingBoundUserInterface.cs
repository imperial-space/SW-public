using Content.Shared.Imperial.Medieval.Trading;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client.Imperial.Medieval.Trading;

[UsedImplicitly]
public sealed class TradingBoundUserInterface : BoundUserInterface
{
    private TradingMenu? _menu;
    private readonly TradingExamineSystem _examineSystem;
    private bool _isOwner;
    private bool _canBuy;
    private bool _isPublic;

    public TradingBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
        _examineSystem = EntMan.System<TradingExamineSystem>();
    }

    protected override void Open()
    {
        base.Open();
        _menu = this.CreateWindow<TradingMenu>();
        _menu.OnBuy += (commodity, price) => SendPurchaseMessage(new TradingBuyMessage(commodity, price));
        _menu.OnSell += commodity => SendOwnerMessage(new TradingSellMessage(commodity));
        _menu.OnBuyOffer += (offer, price) => SendPurchaseMessage(new TradingBuyOfferMessage(offer, price));
        _menu.OnSellOffer += offer => SendOwnerMessage(new TradingSellOfferMessage(offer));
        _menu.OnSelectCommodity += commodity => SendMessage(new TradingSelectCommodityMessage(commodity));
        _menu.OnSelectOffer += offer => SendMessage(new TradingSelectOfferMessage(offer));
        _menu.OnCreateSellOffer += price => SendOwnerMessage(new TradingCreateSellOfferMessage(price));
        _menu.OnPrepareUnitSellOffer += price => SendOwnerMessage(new TradingPrepareUnitSellOfferMessage(price));
        _menu.OnCreateUnitSellOffers += (request, amount) =>
            SendOwnerMessage(new TradingCreateUnitSellOffersMessage(request, amount));
        _menu.OnCreateBuyOffer += (commodity, price) => SendOwnerMessage(new TradingCreateBuyOfferMessage(commodity, price));
        _menu.OnCreateBuyOfferFromHeld += price => SendOwnerMessage(new TradingCreateBuyOfferFromHeldMessage(price));
        _menu.OnCancelOffer += id => SendOwnerMessage(new TradingCancelOfferMessage(id));
        _menu.OnCreateBidReceipt += (offer, amount) =>
            SendOwnerMessage(new TradingCreateBidReceiptMessage(offer, amount));
        _menu.OnCollectStoredItem += item => SendOwnerMessage(new TradingCollectStoredItemMessage(item));
        _menu.OnCollectSaleRevenue += sale => SendOwnerMessage(new TradingCollectSaleRevenueMessage(sale));
        _menu.OnExamineItem += item =>
        {
            _examineSystem.Begin(Owner, EntMan.GetEntity(item));
            SendMessage(new TradingExamineItemMessage(item));
        };
        _menu.OnExamineCommodity += (commodity, product) =>
        {
            _examineSystem.Begin(Owner, _menu.GetPrototypeExamineEntity(product), commodity);
            SendMessage(new TradingExamineCommodityMessage(commodity));
        };
        _menu.OnWithdraw += amount => SendOwnerMessage(new TradingRequestWithdrawMessage(amount));
        _menu.OnBuyPublicListing += listing => SendPublicMessage(new TradingBuyPublicListingMessage(listing));
        _menu.OnCancelPublicListing += listing => SendPublicMessage(new TradingCancelPublicListingMessage(listing));
        _menu.OnListStagedItem += (stagedItem, price) =>
            SendPublicMessage(new TradingListStagedItemMessage(stagedItem, price));
        _menu.OnSellStagedItem += stagedItem => SendPublicMessage(new TradingSellStagedItemMessage(stagedItem));
        _menu.OnFulfillStagedItem += stagedItem => SendPublicMessage(new TradingFulfillStagedItemMessage(stagedItem));
        _menu.OnWithdrawStagedItem += stagedItem => SendPublicMessage(new TradingWithdrawStagedItemMessage(stagedItem));
        _menu.OnCollectPublicSaleRevenue += sale => SendPublicMessage(new TradingCollectPublicSaleRevenueMessage(sale));
        SendMessage(new TradingRequestUpdateInterfaceMessage());
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is TradingUpdateState update)
        {
            _isOwner = update.IsOwner;
            _canBuy = update.IsOwner || update.IsPublic;
            _isPublic = update.IsPublic;
            _menu?.UpdateState(update);
        }
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is TradingUpdateInterfaceMessage update)
        {
            _isOwner = update.State.IsOwner;
            _canBuy = update.State.IsOwner || update.State.IsPublic;
            _isPublic = update.State.IsPublic;
            _menu?.UpdateState(update.State);
        }
        else if (message is TradingExamineInfoMessage examine)
        {
            if (_menu == null)
                return;

            var target = examine.PreviewProduct is { } product
                ? _menu.GetPrototypeExamineEntity(product)
                : EntMan.GetEntity(examine.Item);
            _examineSystem.Open(
                Owner,
                target,
                examine.Message,
                examine.Verbs,
                examine.CommodityId,
                verb => SendMessage(new TradingExecuteExamineVerbMessage(examine.Item, verb)));
        }
        else if (message is TradingUnitSellOfferPreparedMessage prepared)
        {
            _menu?.OpenUnitSellWindow(prepared);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _examineSystem.Close(Owner);
            _menu?.StopTrackingHands();
        }

        base.Dispose(disposing);
    }

    private void SendOwnerMessage(BoundUserInterfaceMessage message)
    {
        if (_isOwner)
            SendMessage(message);
    }

    private void SendPurchaseMessage(BoundUserInterfaceMessage message)
    {
        if (_canBuy)
            SendMessage(message);
    }

    private void SendPublicMessage(BoundUserInterfaceMessage message)
    {
        if (_isPublic)
            SendMessage(message);
    }
}
