using System.Linq;
using Content.Shared.Imperial.Medieval.Trading;
using Content.Shared.Store;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.Trading;

public sealed partial class TradingSystem
{
    internal TradingMarketComponent? RoadMarket => TryGetMarket(out var market) ? market.Comp : null;

    internal void SetRoadRate(IEnumerable<EntProtoId> products, int percent)
    {
        if (!TryGetMarket(out var market))
            return;

        foreach (var product in products)
        {
            if (percent > 0)
                market.Comp.RoadRates[product] = percent;
            else
                market.Comp.RoadRates.Remove(product);
        }
        foreach (var offer in market.Comp.Offers.Values)
            offer.RoadPercent = market.Comp.RoadRates.GetValueOrDefault(offer.Product);
        UpdateAllInterfaces(market);
    }

    private bool ConfirmQuote(EntityUid pit, TradingComponent component, EntityUid user,
        TradingMarketOffer offer, int quoted)
    {
        if (quoted == offer.Quote)
            return true;
        _popup.PopupEntity(Loc.GetString("road-price-changed", ("price", offer.Quote)), user, user);
        UpdateUserInterface(user, pit, component);
        return false;
    }

    private static readonly ProtoId<CurrencyPrototype> ContractCurrency = "Revent";

    internal bool ReserveRevents(EntityUid user, int amount) =>
        amount > 0 && TrySpendPublicCurrency(user, ContractCurrency, amount);

    internal void DeliverRevents(EntityUid user, int amount)
    {
        if (amount > 0)
            SpawnCurrencyFor(user, _prototypeManager.Index(ContractCurrency).Cash!, amount);
    }
}
