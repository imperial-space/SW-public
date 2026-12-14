using System.Numerics;
using Content.Shared.Imperial.Medieval.Salary;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client.Imperial.Medieval.Salary;

public sealed class MedievalTreasuryBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private MedievalTreasuryWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = new MedievalTreasuryWindow();
        _window.OnClose += Close;
        _window.Refresh += () => SendMessage(new MedievalTreasuryRefreshMessage());
        _window.DepositReserves += amount => SendMessage(new MedievalTreasuryDepositMessage(amount));
        _window.SetBalance += (account, amount) => SendMessage(new MedievalTreasurySetBalanceMessage(account, amount));
        _window.Withdraw += (account, amount) => SendMessage(new MedievalTreasuryWithdrawMessage(account, amount));
        _window.SetTax += (group, amount) => SendMessage(new MedievalTreasurySetTaxMessage(group, amount));
        _window.OpenCentered();
        SendMessage(new MedievalTreasuryRefreshMessage());
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is MedievalTreasuryStateMessage state)
            _window?.Populate(state);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _window?.Close();
    }
}

public sealed class MedievalTreasuryWindow : DefaultWindow
{
    public event Action? Refresh;
    public event Action<int>? DepositReserves;
    public event Action<NetEntity, int>? SetBalance;
    public event Action<NetEntity, int>? Withdraw;
    public event Action<MedievalBankTaxGroup, int>? SetTax;

    private readonly Label _reserves;
    private readonly Label _liabilities;
    private readonly Label _held;
    private readonly Label _error;
    private readonly LineEdit _depositAmount;
    private readonly BoxContainer _taxRows;
    private readonly BoxContainer _accounts;

    public MedievalTreasuryWindow()
    {
        Title = Loc.GetString("medieval-bank-title");
        SetSize = new Vector2(740, 630);

        var background = new PanelContainer
        {
            HorizontalExpand = true,
            VerticalExpand = true,
            PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#1c1820") },
        };
        Contents.AddChild(background);

        var content = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 8,
            HorizontalExpand = true,
            VerticalExpand = true,
            Margin = new Thickness(14),
        };
        background.AddChild(content);

        content.AddChild(new Label
        {
            Text = Loc.GetString("medieval-bank-heading"),
            FontColorOverride = Color.FromHex("#d8bd8b"),
        });
        _reserves = new Label { FontColorOverride = Color.FromHex("#e9d8a8") };
        _liabilities = new Label { FontColorOverride = Color.FromHex("#b9aaca") };
        _held = new Label { FontColorOverride = Color.FromHex("#a8c0bd") };
        content.AddChild(_reserves);
        content.AddChild(_liabilities);
        content.AddChild(_held);

        var depositRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 8 };
        _depositAmount = new LineEdit { Text = "1", MinWidth = 100 };
        var depositButton = new Button { Text = Loc.GetString("medieval-bank-deposit-reserves") };
        depositButton.OnPressed += _ => Submit(_depositAmount, DepositReserves);
        depositRow.AddChild(_depositAmount);
        depositRow.AddChild(depositButton);
        content.AddChild(depositRow);

        _error = new Label { FontColorOverride = Color.FromHex("#e98388") };
        content.AddChild(_error);
        content.AddChild(Section(Loc.GetString("medieval-bank-taxes")));
        _taxRows = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
        content.AddChild(_taxRows);

        content.AddChild(Section(Loc.GetString("medieval-bank-accounts")));
        var scroll = new ScrollContainer { VerticalExpand = true, HorizontalExpand = true };
        _accounts = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 5,
            HorizontalExpand = true,
        };
        scroll.AddChild(_accounts);
        content.AddChild(scroll);

        var refresh = new Button { Text = Loc.GetString("medieval-atm-ui-refresh") };
        refresh.OnPressed += _ => Refresh?.Invoke();
        content.AddChild(refresh);
    }

    private static Label Section(string text) => new()
    {
        Text = text,
        FontColorOverride = Color.FromHex("#d8bd8b"),
        Margin = new Thickness(0, 7, 0, 0),
    };

    public void Populate(MedievalTreasuryStateMessage state)
    {
        _reserves.Text = Loc.GetString("medieval-bank-reserves", ("amount", state.Reserves));
        _liabilities.Text = Loc.GetString("medieval-bank-liabilities", ("amount", state.Liabilities));
        _held.Text = Loc.GetString("medieval-atm-ui-held", ("amount", state.HeldCash));
        _error.Text = string.Empty;

        _taxRows.DisposeAllChildren();
        foreach (var group in Enum.GetValues<MedievalBankTaxGroup>())
        {
            var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 7 };
            var rate = group < (MedievalBankTaxGroup) state.DailyTaxes.Length ? state.DailyTaxes[(int) group] : 5;
            var edit = new LineEdit { Text = rate.ToString(), MinWidth = 85 };
            var save = new Button { Text = Loc.GetString("medieval-bank-save") };
            save.OnPressed += _ => Submit(edit, value => SetTax?.Invoke(group, value), allowZero: true);
            row.AddChild(new Label
            {
                Text = Loc.GetString(GroupKey(group)),
                MinWidth = 150,
                FontColorOverride = Color.FromHex("#d6c6ab"),
            });
            row.AddChild(edit);
            row.AddChild(save);
            _taxRows.AddChild(row);
        }

        _accounts.DisposeAllChildren();
        if (state.Accounts.Count == 0)
        {
            _accounts.AddChild(new Label { Text = Loc.GetString("medieval-bank-no-accounts") });
            return;
        }

        foreach (var account in state.Accounts)
        {
            var panel = new PanelContainer
            {
                HorizontalExpand = true,
                PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#29232b") },
            };
            var row = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Horizontal,
                SeparationOverride = 6,
                Margin = new Thickness(7, 5),
                HorizontalExpand = true,
            };
            panel.AddChild(row);

            row.AddChild(new Label
            {
                Text = Loc.GetString("medieval-bank-account",
                    ("name", account.Name), ("group", Loc.GetString(GroupKey(account.Group))), ("balance", account.Balance)),
                MinWidth = 305,
                FontColorOverride = Color.FromHex("#e7d8c1"),
            });

            var balanceEdit = new LineEdit { Text = account.Balance.ToString(), MinWidth = 75 };
            var set = new Button { Text = Loc.GetString("medieval-bank-save") };
            set.OnPressed += _ => Submit(balanceEdit, amount => SetBalance?.Invoke(account.Entity, amount), allowZero: true);
            var withdrawEdit = new LineEdit { Text = "1", MinWidth = 65 };
            var withdraw = new Button { Text = Loc.GetString("medieval-bank-withdraw-button") };
            withdraw.OnPressed += _ => Submit(withdrawEdit, amount => Withdraw?.Invoke(account.Entity, amount));
            row.AddChild(balanceEdit);
            row.AddChild(set);
            row.AddChild(withdrawEdit);
            row.AddChild(withdraw);
            _accounts.AddChild(panel);
        }
    }

    private void Submit(LineEdit input, Action<int>? action, bool allowZero = false)
    {
        if (!int.TryParse(input.Text, out var value) || value < (allowZero ? 0 : 1))
        {
            _error.Text = Loc.GetString("medieval-bank-invalid-amount");
            return;
        }

        _error.Text = string.Empty;
        action?.Invoke(value);
    }

    private static string GroupKey(MedievalBankTaxGroup group) => group switch
    {
        MedievalBankTaxGroup.Citizens => "medieval-bank-group-citizens",
        MedievalBankTaxGroup.Legion => "medieval-bank-group-legion",
        MedievalBankTaxGroup.Collegium => "medieval-bank-group-collegium",
        MedievalBankTaxGroup.Village => "medieval-bank-group-village",
        _ => "medieval-bank-group-travellers",
    };
}
