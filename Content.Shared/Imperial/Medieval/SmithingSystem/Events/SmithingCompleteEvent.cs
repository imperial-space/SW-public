namespace Content.Shared.Imperial.Medieval.SmithingSystem.Events;

[ByRefEvent]
public record struct SmithingCompleteEvent
{
    public int Score { get; }

    public EntityUid? Smith { get; }

    public SmithingCompleteEvent(int score, EntityUid? smith = null)
    {
        Smith = smith;
        Score = score;
    }
}
