using Content.Shared.Imperial.Medieval.Skills;
using Content.Shared.MeleeParry;

public static class MedievalWeaponExtensions
{
    public static ParryParameters GetParryData(this MedievalWeaponSkillId skill)
    {
        return skill switch
        {
            // Булавы
            MedievalWeaponSkillId.OneHandedBlunt => new ParryParameters(1f, 1f),

            // Мечи (Сабля, Меч, Фальшион)
            MedievalWeaponSkillId.OneHandedSlashLarge => new ParryParameters(1f, 1),

            // Коротышы (Короткий меч, кинжалы)
            MedievalWeaponSkillId.OneHandedSlashSmall => new ParryParameters(1f, 1f),
            MedievalWeaponSkillId.OneHandedBluntLight => new ParryParameters(1f, 1f),

            // Двуручки (Цвайхер, Клеймор)
            MedievalWeaponSkillId.TwoHanded => new ParryParameters(1f, 1f),

            // Копья
            MedievalWeaponSkillId.Spear => new ParryParameters(1f, 1f),

            // Дефолт для щитов или безоружного боя
            MedievalWeaponSkillId.Shield => new ParryParameters(1f, 1f),
            _ => new ParryParameters(1f, 1f)
        };
    }
}
