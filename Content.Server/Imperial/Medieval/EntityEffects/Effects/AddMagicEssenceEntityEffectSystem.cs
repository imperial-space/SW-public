using Content.Server.Imperial.Medieval.Magic.BindStoreOnEquip;
using Content.Shared.EntityEffects;
using Content.Shared.Imperial.Medieval.EntityEffects;
using Robust.Shared.Random;

namespace Content.Server.Imperial.Medieval.EntityEffects;

public sealed partial class AddMagicEssenceEffectSystem : EntityEffectSystem<MetaDataComponent, AddMagicEssence>
{
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly BindStoreOnEquipSystem _grimoire = default!;

    protected override void Effect(Entity<MetaDataComponent> entity, ref EntityEffectEvent<AddMagicEssence> args)
    {
        if (args.User is { } performer && _random.Prob(args.Effect.EssenceAddProbability))
            _grimoire.TryAddCurrency(performer, args.Effect.AddedEssences);
    }
}
