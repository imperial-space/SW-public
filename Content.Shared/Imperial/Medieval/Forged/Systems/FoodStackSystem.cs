using Content.Shared.Imperial.Medieval.Forged;
using Content.Shared.Nutrition.Components;
using Content.Shared.Stacks;

namespace Content.Shared.Nutrition.EntitySystems;

public sealed class FoodStackSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<FoodStackComponent, IngestedEvent>(OnIngested,
            before: new[] { typeof(SharedStackSystem) },
            after: new[] { typeof(IngestionSystem) });
    }

    private void OnIngested(EntityUid uid, FoodStackComponent component, ref IngestedEvent args)
    {
        if (!TryComp<StackComponent>(uid, out var stack))
            return;

        if (stack.Count > 1)
        {
            args.Destroy = false;
            // SharedStackSystem requests the refill in BeforeIngestedEvent.
            args.Handled = true;
        }
    }
}
