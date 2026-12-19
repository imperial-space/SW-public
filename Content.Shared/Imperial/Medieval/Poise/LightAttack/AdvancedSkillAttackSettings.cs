using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

/// <summary>
/// Runtime snapshot of an attack whose statistics are supplied by a combat skill rather than
/// inherited from the weapon. Combat Skills Core constructs this profile; Advanced Combat owns
/// its execution and networking.
/// </summary>
[Serializable, NetSerializable]
public sealed class AdvancedSkillAttackSettings : IEquatable<AdvancedSkillAttackSettings>
{
    public DamageSpecifier Damage = new();
    public int PoiseDamage;
    public float StaminaDamage;
    public float WindupSeconds;
    public float RecoverySeconds;

    // Positive stages belong to one uninterrupted, automatic attack sequence.
    // Only the first stage receives the ordinary input preparation delay.
    public int SequenceStage;
    public bool? SwingLeft;
    public float Range;
    public float RaycastArcDegrees;
    public float ClickDamageModifier = 1f;
    public bool ResistanceBypass;
    public string? Animation;
    public float AnimationAngleDegrees = 60f;
    public float AnimationRotationDegrees;
    public float AnimationLength = 0.45f;
    public float AnimationOffset = 1f;

    /// <summary>Allows Core to explicitly permit starting during the weapon's normal recovery.</summary>
    public bool BypassWeaponReadiness;

    /// <summary>Core decides whether this attack requires combat mode; Advanced Combat enforces it while winding up.</summary>
    public bool RequireCombatMode = true;

    /// <summary>When false, a perfect parry of this strike resolves as a normal parry.</summary>
    public bool AllowPerfectParry = true;

    /// <summary>Whether a successful parry applies the normal attacker and weapon lockout.</summary>
    public bool ApplyParryLockout = true;

    /// <summary>Whether parrying this strike can turn the defender's pending attack into a counterattack.</summary>
    public bool AllowParryCounterattack = true;

    /// <summary>Null for ordinary skill attacks; otherwise the final lead time reserved for observer prediction.</summary>
    public float? ModificationLeadSeconds;

    private bool HasAnyDamage()
    {
        if (Damage.AnyPositive())
            return true;

        if (PoiseDamage > 0)
            return true;

        if (StaminaDamage > 0f)
            return true;

        return false;
    }

    public bool IsValid()
    {
        if (ModificationLeadSeconds is { } lead)
        {
            if (!float.IsFinite(lead) || lead < 0f)
                return false;
            if (lead > int.MaxValue)
                return false;
        }

        if (Damage == null)
            return false;

        if (PoiseDamage < 0)
            return false;

        if (!float.IsFinite(StaminaDamage))
            return false;

        if (StaminaDamage < 0f)
            return false;

        if (!HasAnyDamage())
            return false;

        if (!float.IsFinite(WindupSeconds))
            return false;

        if (WindupSeconds < 0f)
            return false;

        if (!float.IsFinite(RecoverySeconds))
            return false;

        if (RecoverySeconds < 0f || SequenceStage < 0)
            return false;

        if (RecoverySeconds > TimeSpan.MaxValue.TotalSeconds)
            return false;

        if (!float.IsFinite(Range))
            return false;

        if (Range <= 0f)
            return false;

        if (!float.IsFinite(Range * Range))
            return false;

        if (!float.IsFinite(RaycastArcDegrees))
            return false;

        if (RaycastArcDegrees < 0f)
            return false;

        if (RaycastArcDegrees > 360f)
            return false;

        if (!float.IsFinite(ClickDamageModifier))
            return false;

        if (ClickDamageModifier < 0f)
            return false;

        if (!float.IsFinite(AnimationAngleDegrees))
            return false;

        if (!float.IsFinite(AnimationRotationDegrees))
            return false;

        if (!float.IsFinite(AnimationLength))
            return false;

        if (AnimationLength < 0f)
            return false;

        if (!float.IsFinite(AnimationOffset))
            return false;

        foreach (var amount in Damage.DamageDict.Values)
        {
            if (!float.IsFinite(amount.Float()))
                return false;

            if (amount < FixedPoint2.Zero)
                return false;
        }

        if (Animation != null)
        {
            if (string.IsNullOrWhiteSpace(Animation))
                return false;
        }

        return true;
    }

    public AdvancedSkillAttackSettings Clone()
        => new()
        {
            Damage = new DamageSpecifier(Damage),
            PoiseDamage = PoiseDamage,
            StaminaDamage = StaminaDamage,
            WindupSeconds = WindupSeconds,
            RecoverySeconds = RecoverySeconds,
            SequenceStage = SequenceStage,
            SwingLeft = SwingLeft,
            Range = Range,
            RaycastArcDegrees = RaycastArcDegrees,
            ClickDamageModifier = ClickDamageModifier,
            ResistanceBypass = ResistanceBypass,
            Animation = Animation,
            AnimationAngleDegrees = AnimationAngleDegrees,
            AnimationRotationDegrees = AnimationRotationDegrees,
            AnimationLength = AnimationLength,
            AnimationOffset = AnimationOffset,
            BypassWeaponReadiness = BypassWeaponReadiness,
            RequireCombatMode = RequireCombatMode,
            ModificationLeadSeconds = ModificationLeadSeconds,
            AllowPerfectParry = AllowPerfectParry,
            ApplyParryLockout = ApplyParryLockout,
            AllowParryCounterattack = AllowParryCounterattack,
        };

    public bool Equals(AdvancedSkillAttackSettings? other)
    {
        if (other == null)
            return false;

        if (!Damage.Equals(other.Damage))
            return false;

        if (PoiseDamage != other.PoiseDamage)
            return false;

        if (!StaminaDamage.Equals(other.StaminaDamage))
            return false;

        if (!WindupSeconds.Equals(other.WindupSeconds))
            return false;

        if (SequenceStage != other.SequenceStage || SwingLeft != other.SwingLeft)
            return false;

        if (!RecoverySeconds.Equals(other.RecoverySeconds))
            return false;

        if (!Range.Equals(other.Range))
            return false;

        if (!RaycastArcDegrees.Equals(other.RaycastArcDegrees))
            return false;

        if (!ClickDamageModifier.Equals(other.ClickDamageModifier))
            return false;

        if (ResistanceBypass != other.ResistanceBypass)
            return false;

        if (Animation != other.Animation)
            return false;

        if (!AnimationAngleDegrees.Equals(other.AnimationAngleDegrees))
            return false;

        if (!AnimationRotationDegrees.Equals(other.AnimationRotationDegrees))
            return false;

        if (!AnimationLength.Equals(other.AnimationLength))
            return false;

        if (!AnimationOffset.Equals(other.AnimationOffset))
            return false;

        if (BypassWeaponReadiness != other.BypassWeaponReadiness)
            return false;

        if (ModificationLeadSeconds != other.ModificationLeadSeconds)
            return false;

        if (AllowPerfectParry != other.AllowPerfectParry)
            return false;

        if (ApplyParryLockout != other.ApplyParryLockout)
            return false;

        if (AllowParryCounterattack != other.AllowParryCounterattack)
            return false;

        return RequireCombatMode == other.RequireCombatMode;
    }

    public override bool Equals(object? obj)
    {
        if (obj is not AdvancedSkillAttackSettings other)
            return false;

        return Equals(other);
    }

    public override int GetHashCode()
        => HashCode.Combine(
            HashCode.Combine(Damage, PoiseDamage, StaminaDamage, WindupSeconds, RecoverySeconds, Range, RaycastArcDegrees, ClickDamageModifier),
            HashCode.Combine(ResistanceBypass, Animation, AnimationAngleDegrees, AnimationRotationDegrees,
                AnimationLength, AnimationOffset, BypassWeaponReadiness, RequireCombatMode),
            ModificationLeadSeconds, AllowPerfectParry, ApplyParryLockout, AllowParryCounterattack, SequenceStage, SwingLeft);
}
