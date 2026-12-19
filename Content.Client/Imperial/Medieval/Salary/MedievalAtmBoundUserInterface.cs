using System.Numerics;
using Content.Shared.Imperial.Medieval.Salary;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client.Imperial.Medieval.Salary;

public sealed class MedievalAtmBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private MedievalAtmWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = new MedievalAtmWindow();
        _window.OnClose += Close;
        _window.Deposit += amount => SendMessage(new MedievalAtmDepositMessage(amount));
        _window.Withdraw += amount => SendMessage(new MedievalAtmWithdrawMessage(amount));
        _window.Refresh += () => SendMessage(new MedievalAtmRefreshMessage());
        _window.OpenCentered();
        SendMessage(new MedievalAtmRefreshMessage());
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is MedievalAtmBalanceMessage balance)
            _window?.SetBalance(balance.Balance, balance.HeldCash, balance.Available);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _window?.Close();
    }
}

public sealed class MedievalAtmWindow : DefaultWindow
{
    public event Action<int>? Deposit;
    public event Action<int>? Withdraw;
    public event Action? Refresh;

    private readonly Label _balance;
    private readonly Label _available;
    private readonly Label _held;
    private readonly Label _error;
    private readonly LineEdit _amount;
    private int _availableValue;
    private int _heldValue;

    public MedievalAtmWindow()
    {
        Title = Loc.GetString("medieval-atm-ui-title");
        SetSize = new Vector2(430, 338);

        var background = new PanelContainer
        {
            HorizontalExpand = true,
            VerticalExpand = true,
            PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#161726") },
        };
        Contents.AddChild(background);

        var column = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 10,
            HorizontalExpand = true,
            Margin = new Thickness(18),
        };
        background.AddChild(column);

        column.AddChild(new Label
        {
            Text = Loc.GetString("medieval-atm-ui-heading"),
            FontColorOverride = Color.FromHex("#dcc58a"),
        });
        _balance = new Label { FontColorOverride = Color.FromHex("#f4e3b2") };
        _available = new Label { FontColorOverride = Color.FromHex("#f4e3b2") };
        _held = new Label { FontColorOverride = Color.FromHex("#a8b9cf") };
        column.AddChild(_balance);
        column.AddChild(_available);
        column.AddChild(_held);
        column.AddChild(new PanelContainer
        {
            SetHeight = 1,
            PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#766a54") },
        });

        column.AddChild(new Label
        {
            Text = Loc.GetString("medieval-atm-ui-amount"),
            FontColorOverride = Color.FromHex("#dcc58a"),
        });
        _amount = new LineEdit { Text = "1", HorizontalExpand = true };
        column.AddChild(_amount);

        var actions = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 8 };
        var deposit = new Button { Text = Loc.GetString("medieval-atm-ui-deposit"), HorizontalExpand = true };
        var withdraw = new Button { Text = Loc.GetString("medieval-atm-ui-withdraw"), HorizontalExpand = true };
        deposit.OnPressed += _ => Submit(Deposit);
        withdraw.OnPressed += _ => Submit(Withdraw);
        actions.AddChild(deposit);
        actions.AddChild(withdraw);
        column.AddChild(actions);

        var shortcuts = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 8 };
        var allHeld = new Button { Text = Loc.GetString("medieval-atm-ui-all-held"), HorizontalExpand = true };
        var allBalance = new Button { Text = Loc.GetString("medieval-atm-ui-all-balance"), HorizontalExpand = true };
        allHeld.OnPressed += _ => SubmitAmount(_heldValue, Deposit);
        allBalance.OnPressed += _ => SubmitAmount(_availableValue, Withdraw);
        shortcuts.AddChild(allHeld);
        shortcuts.AddChild(allBalance);
        column.AddChild(shortcuts);

        _error = new Label { FontColorOverride = Color.FromHex("#e97986") };
        column.AddChild(_error);

        var refresh = new Button { Text = Loc.GetString("medieval-atm-ui-refresh") };
        refresh.OnPressed += _ => Refresh?.Invoke();
        column.AddChild(refresh);
    }

    public void SetBalance(int balance, int heldCash, int available)
    {
        _availableValue = available;
        _heldValue = heldCash;
        _balance.Text = Loc.GetString("medieval-atm-ui-balance", ("amount", balance));
        _available.Text = Loc.GetString("medieval-bank-atm-available", ("amount", available));
        _held.Text = Loc.GetString("medieval-atm-ui-held", ("amount", heldCash));
        _error.Text = string.Empty;
    }

    private void Submit(Action<int>? action)
    {
        if (!int.TryParse(_amount.Text, out var amount))
        {
            _error.Text = Loc.GetString("medieval-atm-ui-invalid-amount");
            return;
        }

        SubmitAmount(amount, action);
    }

    private void SubmitAmount(int amount, Action<int>? action)
    {
        if (amount <= 0)
        {
            _error.Text = Loc.GetString("medieval-atm-ui-invalid-amount");
            return;
        }

        _error.Text = string.Empty;
        action?.Invoke(amount);
    }
}
