using Content.Shared.Damage.Systems;
using Content.Shared.Damage.Components;
using Content.Shared.Examine;
using Content.Shared.Damage;

namespace Content.Server.DamageCheck;
public sealed partial class DamageCheckSystem : EntitySystem
{
    [Dependency] private readonly DamageableSystem _damage = default!;
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DamageCheckableComponent, ExaminedEvent>(OnExamine);
    }
    private void OnExamine(EntityUid uid, DamageCheckableComponent comp, ExaminedEvent args)
    {
        // Bad shitcode for gates. Fix later
        if (!TryComp<DamageableComponent>(uid, out var damageable)) return;
        var totalDamage = _damage.GetTotalDamage((uid, damageable));
        if (totalDamage > 3600)
            args.PushMarkup("[color=red]Объект весь покрыт крупными трещинами и вот-вот развалится[/color]");
        else if (totalDamage > 2700)
            args.PushMarkup("[color=orange]Объект весь покрыт крупными трещинами[/color]");
        else if (totalDamage > 1800)
            args.PushMarkup("[color=orange]По объекту расходятся трещины[/color]");
        else if (totalDamage > 900)
            args.PushMarkup("[color=yellow]Заметны серьезные царапины[/color]");
        else if (totalDamage > 220)
            args.PushMarkup("[color=green]Заметны легкие царапины[/color]");

    }

}
