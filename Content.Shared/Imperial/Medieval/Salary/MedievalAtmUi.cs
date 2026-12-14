using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Salary;

[Serializable, NetSerializable]
public enum MedievalAtmUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public sealed class MedievalAtmBalanceMessage(int balance, int heldCash, int available) : BoundUserInterfaceMessage
{
    public int Balance = balance;
    public int HeldCash = heldCash;
    public int Available = available;
}

[Serializable, NetSerializable]
public sealed class MedievalAtmRefreshMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class MedievalAtmDepositMessage(int amount) : BoundUserInterfaceMessage
{
    public int Amount = amount;
}

[Serializable, NetSerializable]
public sealed class MedievalAtmWithdrawMessage(int amount) : BoundUserInterfaceMessage
{
    public int Amount = amount;
}
