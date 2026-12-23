namespace Content.Shared.Imperial.Medieval.Skills;

[ByRefEvent]
public record struct GetSkillLevelModifiersEvent(string Skill, int Level);
