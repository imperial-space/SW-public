namespace Content.Server.Imperial.Medieval.BoneCradle;

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class MorbiusEventRewardComponent : Component
{
    [DataField]
    public float Radius = 15f;

    [DataField]
    public int PointsPerReward = 1;

    [DataField]
    public TimeSpan RewardInterval = TimeSpan.FromMinutes(1);

    [DataField, AutoPausedField]
    public TimeSpan NextReward;

    [DataField, AutoPausedField]
    public TimeSpan RewardEnd;

    [ViewVariables]
    public bool RewardsEnabled;
}
