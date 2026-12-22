using Content.Shared.Imperial.Medieval.Magic.Mana;
using NUnit.Framework;

namespace Content.Tests.Shared;

[TestFixture]
public sealed class ManaMathTest
{
    [Test]
    public void AdditiveEquipment()
    {
        var combined = ManaMath.Stack(ManaMath.Stack(ManaMath.Stack(ManaMath.Stack(
            1f, 0.9f), 0.7f), 0.8f), 1.3f);
        var natural = ManaMath.Natural(2.5f, 1f);
        Assert.That(ManaMath.Regen(natural,
            ManaMath.EquipmentContribution(natural, combined - 1f, 1f), 1f),
            Is.EqualTo(1.75f).Within(0.00001f));
    }

    [Test]
    public void GlobalEquipmentScalesOnlyContribution()
    {
        Assert.That(ManaMath.EquipmentContribution(2.5f, -0.4f, 0.5f),
            Is.EqualTo(-0.5f).Within(0.00001f));
        Assert.That(ManaMath.Capacity(100f, -20f), Is.EqualTo(80f));
        Assert.That(ManaMath.Capacity(100f, -200f), Is.EqualTo(10f));
        Assert.That(ManaMath.Regen(2.5f, -20f, 1f), Is.EqualTo(0.01f));
    }

    [Test]
    public void UnaffordableUpkeepCancelsAllAndPreservesReservation()
    {
        var result = ManaMath.Passive(25f, 100f, 20f, 2.5f, 6f, 3f, false);
        Assert.That(result.Mana, Is.EqualTo(24.5f));
        Assert.That(result.CancelBeforePayment, Is.True);
        Assert.That(result.CancelMaintained, Is.True);
        Assert.That(result.Critical, Is.False);
    }

    [Test]
    public void ExactlyAffordableUpkeepPaysBeforeCancellation()
    {
        var result = ManaMath.Passive(5f, 100f, 0f, 2f, 6f, 1f, false);
        Assert.That(result.Mana, Is.Zero);
        Assert.That(result.CancelBeforePayment, Is.False);
        Assert.That(result.CancelMaintained, Is.True);
        Assert.That(result.Critical, Is.True);
    }

    [Test]
    public void ExternalDrainCannotSpendReservedMana()
    {
        var result = ManaMath.Passive(25f, 100f, 20f, 2.5f, 0f, 100f, false);
        Assert.That(result.Mana, Is.EqualTo(20f));
        Assert.That(result.Critical, Is.False);
    }

    [Test]
    public void CriticalPersistsUntilThreshold()
    {
        Assert.That(ManaMath.IsCritical(false, 0f, 100f), Is.True);
        Assert.That(ManaMath.IsCritical(false, 1f, 100f), Is.False);
        Assert.That(ManaMath.IsCritical(true, 19f, 100f), Is.True);
        Assert.That(ManaMath.IsCritical(true, 20f, 100f), Is.False);
        var result = ManaMath.Passive(0f, 100f, 0f, 2.5f, 3f, 3f, true);
        Assert.That(result.Mana, Is.Zero);
        Assert.That(result.CancelMaintained, Is.True);
        Assert.That(result.Critical, Is.True);
    }

    [Test]
    public void TransactionLimits()
    {
        Assert.That(ManaMath.ClampTransaction(25f, 100f, 20f, -10f), Is.EqualTo(20f));
        Assert.That(ManaMath.ClampTransaction(95f, 100f, 0f, 10f), Is.EqualTo(100f));
    }
}
