using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Plague;

namespace Content.Server.Imperial.Medieval.Plague;

public sealed partial class ChangeDamage : BasePlagueEffect
{
    [DataField("damage", required: true)]
    public DamageSpecifier DealtDamage;

    public override ChangeDamage CreateInstance()
    {
        return new ChangeDamage()
        {
            Delay = this.Delay,
            Other = this.Other,
            DealtDamage = this.DealtDamage
        };
    }

    protected override void Effect(EntityUid uid, IEntityManager entMan)
    {
        entMan.System<MedievalPlagueSystem>().ChangePlagueDamage(uid, DealtDamage);
    }
}
