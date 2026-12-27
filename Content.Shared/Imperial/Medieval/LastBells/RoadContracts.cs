using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.LastBells;

[Serializable, NetSerializable]
public enum RoadAction : byte { Close, PayOne, PayTwo, PayThree, Add, Cancel, Join, Leave, Guide, Claim }

[Serializable, NetSerializable]
public sealed class RoadCommand(int id, int revision, RoadAction action) : EntityEventArgs
{
    public readonly int Id = id;
    public readonly int Revision = revision;
    public readonly RoadAction Action = action;
}

[Serializable, NetSerializable]
public sealed record RoadCard(int Id, int Revision, string Title, string Goods, string Brief,
    string Contract, string Ledger, string Hint, Dictionary<RoadAction, string> Actions);

[Serializable, NetSerializable]
public sealed class RoadReport(NetEntity user, List<RoadCard> cards, int balance, string history, bool open) : EntityEventArgs
{
    public readonly NetEntity User = user;
    public readonly List<RoadCard> Cards = cards;
    public readonly int Balance = balance;
    public readonly string History = history;
    public readonly bool Open = open;
}
