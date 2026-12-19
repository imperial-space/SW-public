using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Salary;

[Serializable, NetSerializable]
public enum MedievalTreasuryUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public enum MedievalBankTaxGroup : byte
{
    Travellers,
    Citizens,
    Legion,
    Collegium,
    Village
}

[Serializable, NetSerializable]
public record struct MedievalBankAccountInfo(NetEntity Entity, string Name, int Balance, MedievalBankTaxGroup Group);

[Serializable, NetSerializable]
public sealed class MedievalTreasuryStateMessage(
    int reserves,
    long liabilities,
    int heldCash,
    List<MedievalBankAccountInfo> accounts,
    int[] dailyTaxes) : BoundUserInterfaceMessage
{
    public int Reserves = reserves;
    public long Liabilities = liabilities;
    public int HeldCash = heldCash;
    public List<MedievalBankAccountInfo> Accounts = accounts;
    public int[] DailyTaxes = dailyTaxes;
}

[Serializable, NetSerializable]
public sealed class MedievalTreasuryRefreshMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class MedievalTreasuryDepositMessage(int amount) : BoundUserInterfaceMessage
{
    public int Amount = amount;
}

[Serializable, NetSerializable]
public sealed class MedievalTreasurySetBalanceMessage(NetEntity account, int amount) : BoundUserInterfaceMessage
{
    public NetEntity Account = account;
    public int Amount = amount;
}

[Serializable, NetSerializable]
public sealed class MedievalTreasuryWithdrawMessage(NetEntity account, int amount) : BoundUserInterfaceMessage
{
    public NetEntity Account = account;
    public int Amount = amount;
}

[Serializable, NetSerializable]
public sealed class MedievalTreasurySetTaxMessage(MedievalBankTaxGroup group, int amount) : BoundUserInterfaceMessage
{
    public MedievalBankTaxGroup Group = group;
    public int Amount = amount;
}
