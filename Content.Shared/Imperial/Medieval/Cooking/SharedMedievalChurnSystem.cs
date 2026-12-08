using Content.Shared.Chemistry.EntitySystems;

namespace Content.Shared.Imperial.Medieval.Cooking;

public abstract class SharedMedievalChurnSystem : EntitySystem
{
    [Dependency] protected readonly SharedSolutionContainerSystem SolutionContainer = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalChurnComponent, SolutionTransferAttemptEvent>(OnTransferAttempt);
    }

    // only the churned reagent may be poured in
    private void OnTransferAttempt(Entity<MedievalChurnComponent> ent, ref SolutionTransferAttemptEvent args)
    {
        if (args.To != ent.Owner || !SolutionContainer.TryGetDrainableSolution(args.From, out _, out var source))
            return;

        foreach (var reagent in source.Contents)
        {
            if (reagent.Reagent.Prototype == ent.Comp.Reagent.Id)
                continue;

            args.Cancel(Loc.GetString("medieval-churn-wrong-liquid"));
            return;
        }
    }
}
