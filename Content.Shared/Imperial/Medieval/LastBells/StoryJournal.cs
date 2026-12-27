using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.LastBells;

[Serializable, NetSerializable]
public enum StoryAction : byte
{
    Close, Adopt, Redraw, Pause, Resume, Invite, Join, Leave, Withdraw, Inherit, Share, Guide, GuideWest, GuideEast,
    First, Second, Third, Act, Assist, Recover, DeliverWest, DeliverEast, Awaken, Install, Invoke, Dismiss, Relocate,
    EnterMemory, ExitMemory, TellInn, TakeDressing,
}

[Serializable, NetSerializable]
public sealed record StoryOption(StoryAction Action, string Label);

[Serializable, NetSerializable]
public sealed record StoryPage(int Id, int Revision, string Title, string Body, string Hint, List<StoryOption> Actions);

[Serializable, NetSerializable]
public sealed class StoryCommand(int id, int revision, StoryAction action) : EntityEventArgs
{
    public readonly int Id = id;
    public readonly int Revision = revision;
    public readonly StoryAction Action = action;
}

[Serializable, NetSerializable]
public sealed class StoryJournal(NetEntity user, string heading, List<StoryPage> pages, bool open, bool visiting = false) : EntityEventArgs
{
    public readonly NetEntity User = user;
    public readonly string Heading = heading;
    public readonly List<StoryPage> Pages = pages;
    public readonly bool Open = open;
    public readonly bool Visiting = visiting;
}
