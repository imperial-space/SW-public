using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Imperial.Medieval.Cooking;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Cooking;

public sealed class MedievalCoolingSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly DamageOnInteractSystem _damageOnInteract = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MedievalCoolingComponent, DamageOnInteractComponent>();
        while (query.MoveNext(out var uid, out var cooling, out var hot))
        {
            if (cooling.CoolAt is not { } coolAt || now < coolAt)
                continue;

            cooling.CoolAt = null;
            _damageOnInteract.SetIsDamageActiveTo((uid, hot), false);
        }
    }
}
