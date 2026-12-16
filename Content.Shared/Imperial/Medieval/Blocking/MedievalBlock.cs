namespace Content.Shared.Imperial.Medieval.Blocking;

public readonly record struct MedievalBlock(MedievalBlockProfilePrototype Profile, bool Active,
    EntityUid? Shield = null, EntityUid? Weapon = null, bool Hasty = false)
{
    private float Coefficient(float resistance)
    {
        var effective = Math.Clamp(resistance * (Active ? Profile.ActiveResistanceMultiplier : 1f), 0f,
            Math.Clamp(Profile.ResistanceCap, 0f, 1f));
        return 1f - effective * (Active && Hasty && Weapon != null ? 0.75f : 1f);
    }

    public float BruteCoefficient => Coefficient(Profile.BruteResistance);
    public float ElementalCoefficient => Coefficient(Profile.ElementalResistance);
    public float ExplosionCoefficient => Coefficient(Profile.ExplosionResistance);
    public float PoiseAndStaminaCoefficient => Coefficient(Profile.PoiseResistance);
}
