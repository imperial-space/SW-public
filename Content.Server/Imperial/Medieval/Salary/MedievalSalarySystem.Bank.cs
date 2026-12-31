using System.Linq;
using Content.Server.Imperial.Medieval.Citizen;
using Content.Shared.GameTicking;
using Content.Shared.Imperial.Medieval.Calendar;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Imperial.Medieval.Salary;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Stacks;
using Robust.Shared.Audio;

namespace Content.Server.Imperial.Medieval.Salary;

public sealed partial class MedievalSalarySystem
{
    private int _bankReserves;
    private readonly int[] _dailyTaxes = [5, 5, 5, 5, 5];
    private int _lastTaxDay;

    private void InitializeBank()
    {
        SubscribeLocalEvent<CalendarEventStartedEvent>(OnBankDayStarted);
        SubscribeLocalEvent<MedievalTreasuryLedgerComponent, ActivateInWorldEvent>(OnLedgerActivate);
        SubscribeLocalEvent<MedievalTreasuryLedgerComponent, UseInHandEvent>(OnLedgerUseInHand);
        Subs.BuiEvents<MedievalTreasuryLedgerComponent>(MedievalTreasuryUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnLedgerOpened);
            subs.Event<MedievalTreasuryRefreshMessage>(OnLedgerRefresh);
            subs.Event<MedievalTreasuryDepositMessage>(OnLedgerDeposit);
            subs.Event<MedievalTreasurySetBalanceMessage>(OnLedgerSetBalance);
            subs.Event<MedievalTreasuryWithdrawMessage>(OnLedgerWithdraw);
            subs.Event<MedievalTreasurySetTaxMessage>(OnLedgerSetTax);
        });
    }

    private void OnBankRoundCleanup(RoundRestartCleanupEvent args)
    {
        _roles.Clear();
        _bankReserves = 0;
        _lastTaxDay = 0;
        Array.Fill(_dailyTaxes, 5);
    }

    private bool IsBankAccountActive(EntityUid uid) => !TerminatingOrDeleted(uid) && !_mobState.IsDead(uid);

    private MedievalBankTaxGroup GetTaxGroup(EntityUid uid)
    {
        if (TryComp<MedievalFactionMemberComponent>(uid, out var faction))
        {
            if (faction.Faction == "Legion")
                return MedievalBankTaxGroup.Legion;
            if (faction.Faction == "Collegium")
                return MedievalBankTaxGroup.Collegium;
            if (faction.Faction == "Village")
                return MedievalBankTaxGroup.Village;
        }

        return HasComp<CitizenComponent>(uid) ? MedievalBankTaxGroup.Citizens : MedievalBankTaxGroup.Travellers;
    }

    private void OnBankDayStarted(CalendarEventStartedEvent args)
    {
        // The first day begins at round start; the first tax is due when the next day begins.
        if (args.DayNumber <= 0 || args.DayNumber <= _lastTaxDay ||
            (!args.Prototype.Tags.Contains(CalendarSystem.DayTag) && args.EventId != "DefaultCalendarEvent"))
            return;

        _lastTaxDay = args.DayNumber;
        var query = EntityQueryEnumerator<MedievalSalaryReceiverComponent>();
        while (query.MoveNext(out var uid, out var account))
        {
            if (!IsBankAccountActive(uid))
                continue;

            var tax = _dailyTaxes[(int) GetTaxGroup(uid)];
            var charged = Math.Min(account.Balance, tax);
            if (charged <= 0)
                continue;

            // Tax reduces the bank's liability. The coins already in the vault stay there.
            account.Balance -= charged;
            UpdateOpenAtms(uid);
        }

        RefreshOpenLedgers();
    }

    private bool TryWithdrawFromBank(
        EntityUid accountUid,
        EntityUid recipient,
        int amount,
        EntityUid terminal,
        SoundSpecifier? sound)
    {
        if (amount <= 0 ||
            !TryComp<MedievalSalaryReceiverComponent>(accountUid, out var account) ||
            account.Balance < amount)
        {
            _popup.PopupEntity(Loc.GetString("medieval-atm-empty"), terminal, recipient);
            return false;
        }

        if (_bankReserves < amount)
        {
            _popup.PopupEntity(Loc.GetString("medieval-bank-no-reserves"), terminal, recipient);
            return false;
        }

        _bankReserves -= amount;
        account.Balance -= amount;

        foreach (var cash in _stack.SpawnMultipleAtPosition(new Robust.Shared.Prototypes.EntProtoId("MedievalRevent"), amount, Transform(recipient).Coordinates))
        {
            _delivery.Deliver(cash, recipient);
        }

        _audio.PlayPvs(sound, terminal);
        RefreshOpenAtms();
        RefreshOpenLedgers();
        return true;
    }

    private void OnLedgerActivate(Entity<MedievalTreasuryLedgerComponent> ledger, ref ActivateInWorldEvent args)
    {
        if (!args.Handled)
            args.Handled = TryOpenLedger(ledger, args.User);
    }

    private void OnLedgerUseInHand(EntityUid ledger, MedievalTreasuryLedgerComponent comp, UseInHandEvent args)
    {
        if (!args.Handled)
            args.Handled = TryOpenLedger(ledger, args.User);
    }

    private bool TryOpenLedger(EntityUid ledger, EntityUid user)
    {
        return HasComp<MedievalSalaryManagerComponent>(user) && IsActive(user) &&
               _ui.TryOpenUi(ledger, MedievalTreasuryUiKey.Key, user);
    }

    private bool CanUseLedger(EntityUid ledger, EntityUid user)
    {
        return _ui.IsUiOpen(ledger, MedievalTreasuryUiKey.Key, user) &&
               HasComp<MedievalSalaryManagerComponent>(user) &&
               IsActive(user) &&
               _interaction.InRangeUnobstructed(user, ledger);
    }

    private void SendLedgerState(EntityUid ledger, EntityUid user)
    {
        if (!HasComp<MedievalSalaryManagerComponent>(user))
            return;

        var accounts = new List<MedievalBankAccountInfo>();
        long liabilities = 0;
        var query = EntityQueryEnumerator<MedievalSalaryReceiverComponent>();
        while (query.MoveNext(out var uid, out var account))
        {
            if (!IsBankAccountActive(uid))
                continue;

            accounts.Add(new MedievalBankAccountInfo(GetNetEntity(uid), Name(uid), account.Balance, GetTaxGroup(uid)));
            liabilities += account.Balance;
        }

        accounts.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        _ui.ServerSendUiMessage(ledger, MedievalTreasuryUiKey.Key,
            new MedievalTreasuryStateMessage(_bankReserves, liabilities, HeldCash(user), accounts, (int[]) _dailyTaxes.Clone()), user);
    }

    private void RefreshOpenLedgers()
    {
        var query = EntityQueryEnumerator<MedievalTreasuryLedgerComponent>();
        while (query.MoveNext(out var ledger, out _))
        {
            foreach (var actor in _ui.GetActors(ledger, MedievalTreasuryUiKey.Key).ToArray())
                SendLedgerState(ledger, actor);
        }
    }

    private void OnLedgerOpened(EntityUid uid, MedievalTreasuryLedgerComponent comp, BoundUIOpenedEvent args)
    {
        SendLedgerState(uid, args.Actor);
    }

    private void OnLedgerRefresh(EntityUid uid, MedievalTreasuryLedgerComponent comp, MedievalTreasuryRefreshMessage args)
    {
        if (CanUseLedger(uid, args.Actor))
            SendLedgerState(uid, args.Actor);
    }

    private void OnLedgerDeposit(EntityUid uid, MedievalTreasuryLedgerComponent comp, MedievalTreasuryDepositMessage args)
    {
        if (!CanUseLedger(uid, args.Actor))
            return;

        var amount = args.Amount;
        if (amount <= 0 || HeldCash(args.Actor) < amount || _bankReserves > int.MaxValue - amount ||
            !_hands.TryGetActiveItem(args.Actor, out var item) || item is not { } cash ||
            !TryComp<StackComponent>(cash, out var stack))
        {
            _popup.PopupEntity(Loc.GetString("medieval-atm-invalid-cash"), uid, args.Actor);
            SendLedgerState(uid, args.Actor);
            return;
        }

        _stack.SetCount(cash, stack.Count - amount, stack);
        _bankReserves += amount;
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Imperial/Medieval/coin_in.ogg"), uid);
        _popup.PopupEntity(Loc.GetString("medieval-bank-reserve-deposit", ("amount", amount)), uid, args.Actor);
        RefreshOpenAtms();
        RefreshOpenLedgers();
    }

    private void OnLedgerSetBalance(EntityUid uid, MedievalTreasuryLedgerComponent comp, MedievalTreasurySetBalanceMessage args)
    {
        if (!CanUseLedger(uid, args.Actor) || args.Amount < 0 ||
            !TryGetEntity(args.Account, out var target) || !IsBankAccountActive(target.Value) ||
            !TryComp<MedievalSalaryReceiverComponent>(target, out var account))
            return;

        account.Balance = args.Amount;
        _popup.PopupEntity(Loc.GetString("medieval-bank-balance-set"), uid, args.Actor);
        UpdateOpenAtms(target.Value);
        RefreshOpenLedgers();
    }

    private void OnLedgerWithdraw(EntityUid uid, MedievalTreasuryLedgerComponent comp, MedievalTreasuryWithdrawMessage args)
    {
        if (!CanUseLedger(uid, args.Actor) ||
            !TryGetEntity(args.Account, out var target) || !IsBankAccountActive(target.Value))
            return;

        if (TryWithdrawFromBank(target.Value, args.Actor, args.Amount, uid,
                new SoundPathSpecifier("/Audio/Imperial/Medieval/coin_out.ogg")))
            _popup.PopupEntity(Loc.GetString("medieval-bank-withdraw", ("amount", args.Amount)), uid, args.Actor);
    }

    private void OnLedgerSetTax(EntityUid uid, MedievalTreasuryLedgerComponent comp, MedievalTreasurySetTaxMessage args)
    {
        if (!CanUseLedger(uid, args.Actor) || args.Amount < 0 ||
            (int) args.Group < 0 || (int) args.Group >= _dailyTaxes.Length)
            return;

        _dailyTaxes[(int) args.Group] = args.Amount;
        _popup.PopupEntity(Loc.GetString("medieval-bank-tax-set"), uid, args.Actor);
        RefreshOpenLedgers();
    }
}
