using System.Linq;
using Content.Server.Botany.Components;
using Content.Shared.Imperial.Medieval.LastBells;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private string CultivationText(Pilgrim p, Cultivation c)
    {
        if (p.Stage == 1)
            return Loc.GetString("nine-bed-plan", ("plant", Loc.GetString(c.Donation.DisplayName)),
                ("task", Scripture(p.God, "step-1")));

        if (Present(c.Reserve))
        {
            var routes = RoutesFrom(p.User);
            var target = Actors<NineShrineComponent>()
                .Where(s => Present(s.Uid) && Beyond(c.Origin, s.Uid, 12))
                .Select(s => routes.To(_transform.GetMapCoordinates(s.Uid)))
                .OrderBy(route => route?.Cost ?? float.MaxValue).FirstOrDefault();
            var delivery = HasDestination(c.Origin)
                ? Loc.GetString("nine-mark-route", ("route", DirectionsTo(routes.Origin, target)))
                : Loc.GetString("nine-mark-wait", ("seconds", Left(c.LocalDelivery)));
            return Loc.GetString("nine-marked", ("name", GuestName(c.Reserve)), ("delivery", delivery));
        }

        string status;
        if (c.Harvest.FirstOrDefault(pair => Present(pair.Key)) is { Key.Valid: true } pick)
            status = Loc.GetString("nine-crop-picked", ("name", GuestName(pick.Value)));
        else if (LivingCrop(c))
        {
            var soil = Comp<PlantHolderComponent>(c.Plot);
            var routes = RoutesFrom(p.User);
            var route = DirectionsTo(routes.Origin, routes.To(_transform.GetMapCoordinates(c.Plot)));
            var growth = soil.Harvest ? Loc.GetString("nine-crop-ripe") :
                Loc.GetString("nine-crop-growing", ("water", (int) soil.WaterLevel),
                    ("food", (int) soil.NutritionLevel), ("health", (int) soil.Health));
            status = Loc.GetString("nine-crop-where", ("plant", Loc.GetString(c.Plant!.DisplayName)),
                ("growth", growth), ("route", route));
        }
        else
            status = Loc.GetString("nine-crop-lost");

        var backup = ReserveAllowed(c) ? Loc.GetString("nine-crop-spare") :
            Loc.GetString("nine-crop-delay", ("seconds", Left(c.Deadline)));
        return Loc.GetString("nine-crop-status", ("status", status), ("backup", backup));
    }

    private IEnumerable<ShrineOption> CultivationOptions(Pilgrim p, EntityUid site)
    {
        if (p.Stage < 2)
        {
            if (p.Stage == 0 || CanPlantAt(p, site))
                yield return new ShrineOption(ShrineAction.Work, Loc.GetString(p.Stage == 0 ? "nine-sow" : "nine-bed"));
            yield break;
        }
        if (p.Crop is not { } c)
            yield break;
        var held = _hands.GetActiveItem(p.User);
        if (held is { } item && Present(item) && CanDeliver(c, site, item))
        {
            if (_terraDonors.Contains(p.Vow.Account))
            {
                yield return new ShrineOption(ShrineAction.SeedFund, Loc.GetString("nine-try"),
                    Loc.GetString("nine-crop-repeat"));
                yield break;
            }
            yield return new ShrineOption(ShrineAction.SeedFund, Loc.GetString("nine-fund"),
                CultivationQuestion(ShrineAction.SeedFund, site));
            yield return new ShrineOption(ShrineAction.FieldKitchen, Loc.GetString("nine-kitchen"),
                CultivationQuestion(ShrineAction.FieldKitchen, site));
        }
        else if (held is { } spare && CanMarkFruit(c, spare))
            yield return new ShrineOption(ShrineAction.MarkFruit, Loc.GetString("nine-mark"),
                CultivationQuestion(ShrineAction.MarkFruit, site));
    }

    private string CultivationQuestion(ShrineAction action, EntityUid site) => Loc.GetString(action switch
    {
        ShrineAction.MarkFruit => HasDestination(_transform.GetMapCoordinates(site)) ?
            "nine-mark-confirm" : "nine-mark-local",
        ShrineAction.SeedFund => "nine-fund-confirm",
        _ => FoodNeeded(site) == null ? "nine-kitchen-confirm" : "nine-kitchen-supply",
    });
}
