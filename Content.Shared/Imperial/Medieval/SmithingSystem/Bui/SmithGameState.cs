namespace Content.Shared.Imperial.Medieval.SmithingSystem.Bui;

public sealed class SmithGameState(int steps, float maxGameTime)
{
    private readonly Dictionary<SmithHitState, int> _hitStates = new()
    {
        { SmithHitState.Good, 0 },
        { SmithHitState.Neutral, 0 },
        { SmithHitState.Missed, 0 },
        { SmithHitState.Penalty, 0 },
    };

    private int _misclickPenalty;
    public TimeSpan ForceEndTime;
    public TimeSpan StartTime;

    public EntityUid? Smith;
    public bool Started { get; private set; }
    public int StepsTotal { get; } = steps;

    public int CompletedSteps { get; private set; }

    public void Start(TimeSpan currentTime)
    {
        StartTime = currentTime;
        ForceEndTime = currentTime + TimeSpan.FromSeconds(maxGameTime + 5f);

        Started = true;
    }

    public void AddStep(SmithHitState state, bool incrementSteps = true)
    {
        if (CompletedSteps >= StepsTotal)
            return;

        if (incrementSteps)
        {
            _hitStates[state]++;
            CompletedSteps++;
            return;
        }

        if (state == SmithHitState.Missed)
        {
            _misclickPenalty++;
            return;
        }
        _hitStates[state]++;
    }

    public int CalculateScore()
    {
        var score = 0;

        score += _hitStates[SmithHitState.Good];
        score -= _hitStates[SmithHitState.Missed];
        score -= _hitStates[SmithHitState.Penalty] * 6;

        var forceEnded = StepsTotal - CompletedSteps;
        score -= forceEnded;

        score -= _misclickPenalty;

        return score;
    }
}
