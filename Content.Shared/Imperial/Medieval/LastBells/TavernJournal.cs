using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.LastBells;

[Serializable, NetSerializable]
public enum TavernPostVisuals : byte { Symbol }

[Serializable, NetSerializable]
public enum TavernAction : byte
{
    Close, Post, Cancel, Take, Assign, Public, Stake, Pack, Equip, Return, Abandon, Join, Guide,
    Table, Kitchen, Report, Warn, Hint, Replace, Invite, Inspect, Select, Work, Partner, Reset, Rotate,
}

[Serializable, NetSerializable]
public sealed record TavernOption(TavernAction Action, string Label, NetEntity? Guest = null);

[Serializable, NetSerializable]
public sealed record TavernCard(int Id, int Revision, string Title, string Body, string Status, List<TavernOption> Options);

[Serializable, NetSerializable]
public sealed class TavernCommand(NetEntity source, int id, int revision, TavernAction action, NetEntity? guest = null)
    : EntityEventArgs
{
    public readonly NetEntity Source = source;
    public readonly int Id = id;
    public readonly int Revision = revision;
    public readonly TavernAction Action = action;
    public readonly NetEntity? Guest = guest;
}

[Serializable, NetSerializable]
public sealed class TavernJournal(NetEntity user, NetEntity source, string heading, List<TavernCard> cards, bool open)
    : EntityEventArgs
{
    public readonly NetEntity User = user;
    public readonly NetEntity Source = source;
    public readonly string Heading = heading;
    public readonly List<TavernCard> Cards = cards;
    public readonly bool Open = open;
}
