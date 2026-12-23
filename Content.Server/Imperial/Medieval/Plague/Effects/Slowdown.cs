using Content.Shared.Imperial.Medieval.Plague;

namespace Content.Server.Imperial.Medieval.Plague;

public sealed partial class Slowdown : BasePlagueEffect
{
    [DataField(required: true)]
    public float Duration;
    [DataField]
    public float Modifier = 0.9f;

    public override Slowdown CreateInstance()
        => new() { Delay = Delay, Other = Other, Duration = Duration, Modifier = Modifier };

    protected override void Effect(EntityUid uid, IEntityManager entMan)
        => entMan.System<MedievalPlagueSystem>().ApplySlowdown(uid, Duration, Modifier);
}
