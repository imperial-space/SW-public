using Content.Shared.Imperial.Medieval.CombatSkills;
using NUnit.Framework;

namespace Content.Tests.Imperial.Medieval;

[TestFixture]
public sealed class CombatSkillSequenceSettingsTest
{
    [Test]
    public void EvasiveStepCosts()
    {
        var settings = new CombatSkillSequenceSettings
        {
            StaminaCosts = [8f, 12f, 16f], ActivationInterval = 0.3f, ActivationWindow = 4f, Cooldown = 8f,
        };
        Assert.That(settings.IsValid(), Is.True);
        Assert.That(settings.ActivationCount, Is.EqualTo(3));
        Assert.That(settings.GetCost(0), Is.EqualTo(new CombatSkillResourceCost(8f, 0, 0f)));
        Assert.That(settings.GetCost(1), Is.EqualTo(new CombatSkillResourceCost(12f, 0, 0f)));
        Assert.That(settings.GetCost(2), Is.EqualTo(new CombatSkillResourceCost(16f, 0, 0f)));
    }

    [Test]
    public void MixedResourcesAndSnapshot()
    {
        var settings = new CombatSkillSequenceSettings
        {
            StaminaCosts = [5f, 10f], PoiseCosts = [3, 6], ManaCosts = [0f, 4f],
        };
        Assert.That(settings.IsValid(), Is.True);
        var snapshot = settings.Snapshot();
        settings.StaminaCosts[1] = 99f;
        settings.PoiseCosts[1] = 99;
        settings.ManaCosts[1] = 99f;
        settings.Cooldown = 99f;
        Assert.That(snapshot.GetCost(1), Is.EqualTo(new CombatSkillResourceCost(10f, 6, 4f)));
        Assert.That(snapshot.Cooldown, Is.EqualTo(1f));
    }

    [Test]
    public void PoiseOnlyManaOnlyAndFree()
    {
        var poise = new CombatSkillSequenceSettings { PoiseCosts = [6, 8] };
        Assert.That(poise.IsValid(), Is.True);
        Assert.That(poise.GetCost(1), Is.EqualTo(new CombatSkillResourceCost(0f, 8, 0f)));
        var mana = new CombatSkillSequenceSettings { ManaCosts = [12.5f] };
        Assert.That(mana.IsValid(), Is.True);
        Assert.That(mana.GetCost(0), Is.EqualTo(new CombatSkillResourceCost(0f, 0, 12.5f)));
        var free = new CombatSkillSequenceSettings();
        Assert.That(free.IsValid(), Is.True);
        Assert.That(free.ActivationCount, Is.EqualTo(1));
        Assert.That(free.GetCost(0), Is.EqualTo(new CombatSkillResourceCost(0f, 0, 0f)));
    }

    [Test]
    public void RejectMalformedSettings()
    {
        Assert.That(new CombatSkillSequenceSettings { StaminaCosts = [1f, 2f], ManaCosts = [1f] }.IsValid(), Is.False);
        Assert.That(new CombatSkillSequenceSettings { StaminaCosts = [-1f] }.IsValid(), Is.False);
        Assert.That(new CombatSkillSequenceSettings { ManaCosts = [float.NaN] }.IsValid(), Is.False);
        Assert.That(new CombatSkillSequenceSettings { PoiseCosts = [-1] }.IsValid(), Is.False);
        Assert.That(new CombatSkillSequenceSettings { Cooldown = -1f }.IsValid(), Is.False);
        Assert.That(new CombatSkillSequenceSettings { ActivationWindow = 0f }.IsValid(), Is.False);
        Assert.That(new CombatSkillSequenceSettings { ActivationInterval = float.PositiveInfinity }.IsValid(), Is.False);
    }
}
