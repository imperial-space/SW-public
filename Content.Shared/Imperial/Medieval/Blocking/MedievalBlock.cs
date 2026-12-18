namespace Content.Shared.Imperial.Medieval.Blocking;

public readonly record struct MedievalBlock(MedievalBlockProfilePrototype Profile, bool Active,
    EntityUid? Shield = null, EntityUid? Weapon = null, bool Hasty = false, bool HeldInput = false,
    bool GuardPowerMode = false, bool GuardBroken = false, float GuardCapacityAtHit = 0f)
{
    private float Coefficient(float resistance, bool active)
    {
        var effective = Math.Clamp(resistance * (active ? Profile.ActiveResistanceMultiplier : 1f), 0f,
            Math.Clamp(Profile.ResistanceCap, 0f, 1f));
        return 1f - effective * (active && Active && Hasty && Weapon != null ? 0.75f : 1f);
    }

    public float BruteCoefficient
    {
        get
        {
            if (!GuardPowerMode)
                return Coefficient(Profile.BruteResistance, Active);

            if (Shield != null)
                return Active && !GuardBroken ? 0f : Coefficient(Profile.BruteResistance, false);

            // A held weapon uses the ordinary active weapon's resistance, without
            // the hasty penalty (which applies only to an actual hasty block).
            return Coefficient(Profile.BruteResistance, true);
        }
    }

    public float ElementalCoefficient => Coefficient(Profile.ElementalResistance,
        GuardPowerMode ? Shield == null : Active);
    // Explosion and stamina coefficients retain their existing rules.
    public float ExplosionCoefficient => Coefficient(Profile.ExplosionResistance, Active);
    public float PoiseAndStaminaCoefficient => Coefficient(Profile.PoiseResistance, Active);
    public float PoiseCoefficient => GuardPowerMode ? 1f : PoiseAndStaminaCoefficient;
    public bool AbsorbsPoise => GuardPowerMode && !GuardBroken;
}
