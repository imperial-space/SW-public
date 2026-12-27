using Content.Shared.EntityEffects;
using Content.Shared.Popups;
using Content.Shared.Imperial.Medieval.Cult;
using JetBrains.Annotations;
using Robust.Shared.Prototypes;

/// <summary>
/// Удаляет компонент <see cref="DeathCusreComponent"/> с сущности.
/// </summary>
namespace Content.Shared.ChemistryRandomization
{
    [UsedImplicitly]
    public sealed partial class DeleteDeathCurseEffect : EntityEffectBase<DeleteDeathCurseEffect>
    {
        public override string? EntityEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys)
            => Loc.GetString("imperial-medieval-chemistry-remove-death-curse");
    }

    public sealed partial class DeleteDeathCurseEffectSystem : EntityEffectSystem<MetaDataComponent, DeleteDeathCurseEffect>
    {
        protected override void Effect(Entity<MetaDataComponent> entity, ref EntityEffectEvent<DeleteDeathCurseEffect> args)
        {
            if (args.Scale >= 15f || !HasComp<DeathCurseComponent>(entity))
                return;

            RemComp<DeathCurseComponent>(entity);
            EntityManager.System<SharedPopupSystem>().PopupEntity(
                "Ты почувствовал, как тьма покидает твою душу.", entity, entity);
        }
    }
}
