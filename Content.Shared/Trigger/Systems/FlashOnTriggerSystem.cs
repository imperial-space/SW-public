using Content.Shared.Flash;
using Content.Shared.Projectiles;
using Content.Shared.Trigger.Components.Effects;

namespace Content.Shared.Trigger.Systems;

public sealed class FlashOnTriggerSystem : XOnTriggerSystem<FlashOnTriggerComponent>
{
    [Dependency] private readonly SharedFlashSystem _flash = default!;

    protected override void OnTrigger(Entity<FlashOnTriggerComponent> ent, EntityUid target, ref TriggerEvent args)
    {
        // Imperial medieval ProjectileTriggers start
        var user = CompOrNull<ProjectileComponent>(ent.Owner)?.Shooter ?? args.User;
        _flash.FlashArea(target, user, ent.Comp.Range, ent.Comp.Duration, probability: ent.Comp.Probability);
        // Imperial medieval ProjectileTriggers end
        args.Handled = true;
    }
}
