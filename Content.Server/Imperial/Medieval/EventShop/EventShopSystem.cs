using System;
using Content.Server.Imperial.Medieval.Trading;
using Content.Server.Popups;
using Content.Server.Stack;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.Medieval.EventShop;
using Content.Shared.Imperial.Medieval.Trading;
using Content.Shared.Interaction;
using Content.Shared.Stacks;
using Content.Shared.UserInterface;
using Content.Shared.Whitelist;
using Robust.Server.Audio;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.EventShop;

public sealed class EventShopSystem : EntitySystem
{
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly TradingItemDeliverySystem _delivery = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly StackSystem _stack = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelist = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<EventShopComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
        SubscribeLocalEvent<EventShopComponent, BoundUIOpenedEvent>(OnBoundUiOpened);
        SubscribeLocalEvent<EventShopComponent, BoundUserInterfaceMessageAttempt>(OnMessageAttempt);
        SubscribeLocalEvent<EventShopComponent, InteractUsingEvent>(OnInteractUsing);

        Subs.BuiEvents<EventShopComponent>(EventShopUiKey.Key, subs =>
        {
            subs.Event<EventShopBuyMessage>(OnBuyMessage);
        });
    }

    public void BindOwner(EntityUid uid, EventShopComponent comp, EntityUid owner)
    {
        comp.AccountOwner = owner;
    }

    public bool IsOwner(EntityUid user, EventShopComponent comp)
    {
        return comp.AccountOwner == null || comp.AccountOwner == user;
    }

    public void AddBalance(EntityUid uid, EventShopComponent comp, int amount)
    {
        comp.Balance = Math.Max(0, comp.Balance + amount);
        RefreshOpenUis(uid, comp);
    }

    public void CloseUi(EntityUid uid)
    {
        _ui.CloseUi(uid, EventShopUiKey.Key);
    }

    public bool CanUseShop(EntityUid user, EventShopComponent comp)
    {
        if (!_whitelist.IsWhitelistPassOrNull(comp.UserWhitelist, user))
            return false;

        if (comp.OwnerOnly && !IsOwner(user, comp))
            return false;

        return true;
    }

    private void OnOpenAttempt(EntityUid uid, EventShopComponent comp, ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        if (!CanUseShop(args.User, comp))
        {
            args.Cancel();
            if (!string.IsNullOrEmpty(comp.AccessDeniedLocId))
                _popup.PopupEntity(Loc.GetString(comp.AccessDeniedLocId), uid, args.User);
        }
    }

    private void OnBoundUiOpened(EntityUid uid, EventShopComponent comp, BoundUIOpenedEvent args)
    {
        if (args.UiKey is not EventShopUiKey.Key)
            return;

        UpdateUiForActor(uid, comp, args.Actor);
    }

    private void OnMessageAttempt(Entity<EventShopComponent> ent, ref BoundUserInterfaceMessageAttempt args)
    {
        if (!CanUseShop(args.Actor, ent.Comp))
            args.Cancel();
    }

    private void OnBuyMessage(Entity<EventShopComponent> ent, ref EventShopBuyMessage args)
    {
        var (uid, comp) = ent;
        var actor = args.Actor;

        if (!CanUseShop(actor, comp))
            return;

        if (!_proto.TryIndex(comp.Catalog, out var catalog))
            return;

        EventShopCategory? category = null;
        foreach (var cat in catalog.Categories)
        {
            if (cat.Id == args.CategoryId)
            {
                category = cat;
                break;
            }
        }

        if (category == null || args.ItemIndex < 0 || args.ItemIndex >= category.Items.Count)
            return;

        var entry = category.Items[args.ItemIndex];
        if (entry.Cost < 0 || comp.Balance < entry.Cost)
        {
            _audio.PlayGlobal(comp.FailSound, Filter.Entities(actor), false);
            _popup.PopupEntity(Loc.GetString("event-shop-insufficient-balance"), uid, actor);
            return;
        }

        comp.Balance -= entry.Cost;

        var coords = Transform(actor).Coordinates;
        var count = Math.Max(1, entry.Quantity);
        for (var i = 0; i < count; i++)
        {
            var spawned = Spawn(entry.ProductEntity, coords);
            _delivery.Deliver(spawned, actor);
        }

        _audio.PlayGlobal(comp.BuySuccessSound, Filter.Entities(actor), false, AudioParams.Default.WithVolume(-2f));
        RefreshOpenUis(uid, comp);
    }

    private void OnInteractUsing(EntityUid uid, EventShopComponent comp, InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        if (!CanUseShop(args.User, comp))
        {
            if (!string.IsNullOrEmpty(comp.AccessDeniedLocId))
                _popup.PopupEntity(Loc.GetString(comp.AccessDeniedLocId), uid, args.User);
            args.Handled = true;
            return;
        }

        if (TryHandleCurrencyExchange(uid, comp, args))
            return;

        TryHandleSellEntry(uid, comp, args);
    }

    private bool TryHandleCurrencyExchange(EntityUid uid, EventShopComponent comp, InteractUsingEvent args)
    {
        if (comp.CurrencyExchanges.Count == 0 ||
            !TryComp<MedievalCurrencyComponent>(args.Used, out var medCurrency) ||
            !TryComp<StackComponent>(args.Used, out var stack))
        {
            return false;
        }

        foreach (var exchange in comp.CurrencyExchanges)
        {
            if (exchange.RatePerPoint <= 0 ||
                !medCurrency.Price.TryGetValue(exchange.Currency, out var unitPrice) ||
                unitPrice <= FixedPoint2.Zero)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(exchange.StackType) && stack.StackTypeId != exchange.StackType)
                continue;

            args.Handled = true;
            var unit = Math.Max(1, unitPrice.Int());
            var totalValue = unit * stack.Count;
            var points = totalValue / exchange.RatePerPoint;
            if (points <= 0)
            {
                _popup.PopupEntity(
                    Loc.GetString("event-shop-exchange-need-more", ("cost", exchange.RatePerPoint)),
                    uid,
                    args.User);
                return true;
            }

            var spent = points * exchange.RatePerPoint;
            var itemsConsumed = (spent + unit - 1) / unit;
            var remaining = stack.Count - itemsConsumed;
            if (remaining <= 0)
                QueueDel(args.Used);
            else
                _stack.SetCount(args.Used, remaining, stack);

            AddBalance(uid, comp, points);
            _popup.PopupEntity(
                Loc.GetString("event-shop-exchange-success", ("spent", spent), ("points", points), ("balance", comp.Balance)),
                uid,
                args.User);
            return true;
        }

        return false;
    }

    private bool TryHandleSellEntry(EntityUid uid, EventShopComponent comp, InteractUsingEvent args)
    {
        if (comp.SellEntries.Count == 0)
            return false;

        var usedProtoId = MetaData(args.Used).EntityPrototype?.ID;
        foreach (var entry in comp.SellEntries)
        {
            if (entry.Prototype is { } protoId && protoId.Id != usedProtoId)
                continue;

            if (entry.Whitelist != null && !_whitelist.IsWhitelistPass(entry.Whitelist, args.Used))
                continue;

            if (entry.Prototype == null && entry.Whitelist == null)
                continue;

            args.Handled = true;
            AddBalance(uid, comp, entry.Reward);
            _audio.PlayGlobal(comp.BuySuccessSound, Filter.Entities(args.User), false, AudioParams.Default.WithVolume(-2f));
            _popup.PopupEntity(
                Loc.GetString("event-shop-sell-success", ("reward", entry.Reward), ("balance", comp.Balance)),
                uid,
                args.User);
            if (entry.ConsumeItem)
                QueueDel(args.Used);
            return true;
        }

        return false;
    }

    private void RefreshOpenUis(EntityUid uid, EventShopComponent comp)
    {
        foreach (var actor in _ui.GetActors(uid, EventShopUiKey.Key))
        {
            UpdateUiForActor(uid, comp, actor);
        }
    }

    private void UpdateUiForActor(EntityUid uid, EventShopComponent comp, EntityUid actor)
    {
        var state = new EventShopBoundUserInterfaceState(
            comp.Catalog,
            comp.Balance,
            comp.TitleLocId,
            CanUseShop(actor, comp));
        _ui.SetUiState(uid, EventShopUiKey.Key, state);
    }
}
