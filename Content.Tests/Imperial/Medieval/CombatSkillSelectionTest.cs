using Content.Shared.Imperial.Medieval.CombatSkills;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.Tests.Imperial.Medieval;

[TestFixture]
public sealed class CombatSkillSelectionTest
{
    [TestCase("A", "B", "A", "B", "A", "B", false)]
    [TestCase("A", null, "A", null, "A", null, false)]
    [TestCase("A", "B", "C", "D", "A", "C", true)]
    [TestCase("A", "B", "A", "C", "A", "C", true)]
    [TestCase("A", "B", null, null, "A", "B", false)]
    [TestCase(null, null, "A", "B", "A", "B", true)]
    [TestCase("A", "B", "A", null, "A", "B", false)]
    [TestCase("A", null, "A", "B", "A", "B", true)]
    [TestCase("A", "B", null, "C", "A", "B", false)]
    public void DualSelection(string? p, string? s, string? op, string? os,
        string? expectedPrimary, string? expectedSecondary, bool secondaryFromOther)
    {
        var first = new EntityUid(1);
        var second = new EntityUid(2);
        CombatSkillSystem.Slot? Make(EntityUid weapon, string? id, int slot) =>
            id == null ? null : new CombatSkillSystem.Slot(weapon, new EntProtoId(id), slot);
        var result = CombatSkillSystem.SelectDualSlots((Make(first, p, 1), Make(first, s, 2)),
            (Make(second, op, 1), Make(second, os, 2)));
        Assert.That(result.Primary?.Skill.Id, Is.EqualTo(expectedPrimary));
        Assert.That(result.Secondary?.Skill.Id, Is.EqualTo(expectedSecondary));
        if (expectedPrimary != null)
            Assert.That(result.Primary?.Weapon, Is.EqualTo(p == null ? second : first));
        if (expectedSecondary != null)
            Assert.That(result.Secondary?.Weapon, Is.EqualTo(secondaryFromOther ? second : first));
    }
}
