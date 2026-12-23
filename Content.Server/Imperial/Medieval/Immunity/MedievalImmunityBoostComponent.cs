namespace Content.Server.Imperial.Medieval.Immunity;

[RegisterComponent]
public sealed partial class MedievalImmunityBoostComponent : Component
{
    public Dictionary<string, MedievalImmunityBonus> Bonuses = new();
}

public sealed class MedievalImmunityBonus
{
    public float Bonus;
    public TimeSpan Remaining;
}
