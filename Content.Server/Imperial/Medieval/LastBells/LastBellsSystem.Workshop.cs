using System.Linq;
using Robust.Shared.Audio;
using Content.Shared.Imperial.Medieval.LastBells;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    internal sealed class Forging(EntityUid site)
    {
        public EntityUid Site = site;
        public readonly int[] Links = new int[3];
        public int Blows;
        public bool Straight => Links.All(x => x == 0);

        // A blow advances the selected link and each adjacent link by one step, modulo three.
        public void Strike(int index)
        {
            for (var i = 0; i < Links.Length; i++)
                if (Math.Abs(index - i) <= 1)
                    Links[i] = (Links[i] + 1) % 3;
            Blows++;
        }
    }

    private static readonly string[] HammerButtons = ["nine-strike-left", "nine-strike-middle", "nine-strike-right"];
    private static readonly string[] LinkNames = ["nine-link-flat", "nine-link-high", "nine-link-low"];

    private bool CanHeat(Pilgrim p, EntityUid site) => p.Bracket == null &&
        (site != p.Previous || !HasDestination(_transform.GetMapCoordinates(site)));

    private bool HeatBracket(Pilgrim p, EntityUid site)
    {
        if (!CanHeat(p, site) || !Offer(p, Supply.Coal))
            return false;

        // Start from a known solution of three to five blows, then apply its inverse.
        var piece = new Forging(site);
        int[] steps;
        do
        {
            steps = [_random.Next(3), _random.Next(3), _random.Next(3)];
        } while (steps.Sum() is < 3 or > 5);
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < (3 - steps[i]) % 3; j++)
                piece.Strike(i);
        piece.Blows = 0;
        p.Bracket = piece;
        Notice(p, WorkshopText(p));
        return true;
    }

    internal bool StrikeBracket(Pilgrim p, EntityUid site, ShrineAction action)
    {
        var index = (int) action - (int) ShrineAction.StrikeLeft;
        if (index is < 0 or > 2 || p is not { God: Patron.Pirks, Stage: 1, Bracket: { } piece } ||
            CurrentVow(p.User) != p || !Reach(p.User, site) || !HasComp<NineShrineComponent>(site) ||
            Present(piece.Site) && piece.Site != site)
            return false;
        piece.Site = site;
        piece.Strike(index);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Imperial/Medieval/Crafting/Smithing/anvil_hit.ogg"), site);
        if (piece.Straight)
        {
            _brackets++;
            Notice(p, Loc.GetString("nine-link-done", ("count", piece.Blows)));
            CompleteDeed(p, site);
        }
        return true;
    }

    private string WorkshopText(Pilgrim p)
    {
        if (p.Stage == 0)
        {
            var task = Scripture(p.God, p.Carrying ? "carry-0" : "step-0");
            if (p.Carrying && Present(p.Origin) && !HasDestination(_transform.GetMapCoordinates(p.Origin)))
                task = Loc.GetString("nine-smith-local", ("seconds", Left(p.Started + Seconds(30))));
            return Loc.GetString("nine-smith-work", ("task", task),
                ("items", p.Forged.Count(Present)), ("clients", p.Recipients.Count));
        }
        if (p.Stage == 2)
            return Scripture(p.God, "step-2");

        var text = Scripture(p.God, "step-1");
        if (p.Bracket is { } piece)
        {
            var owner = Present(piece.Site) && !Reach(p.User, piece.Site)
                ? DirectionsTo(_transform.GetMapCoordinates(p.User), RoutesFrom(p.User).To(_transform.GetMapCoordinates(piece.Site)))
                : Loc.GetString("nine-link-here");
            text = Loc.GetString("nine-link-play", ("site", owner), ("count", piece.Blows),
                ("left", Loc.GetString(LinkNames[piece.Links[0]])),
                ("middle", Loc.GetString(LinkNames[piece.Links[1]])),
                ("right", Loc.GetString(LinkNames[piece.Links[2]])));
        }
        if (TryComp<PirksOrderComponent>(p.RepairOrder, out var order) && order.Smith == p.User)
            return Loc.GetString("nine-smith-wait", ("task", text), ("order", RepairNote(order)));
        return text;
    }

    private string SmithQuestion(Pilgrim p, ShrineAction action, EntityUid site)
    {
        if (_smithDonors.Contains(p.Vow.Account))
            return Loc.GetString("nine-smith-repeat");
        var reward = action == ShrineAction.RepairKits ? "nine-smith-kit-note" :
            OnProject(site, out _) ? "nine-smith-store-note" : "nine-smith-clamp-note";
        return Loc.GetString("nine-smith-confirm", ("reward", Loc.GetString(reward)),
            ("cost", _hands.GetActiveItem(p.User) is { } item && CanDismantle(p, item)
                ? Loc.GetString("nine-smith-scrap", ("item", GuestName(item)))
                : Loc.GetString("nine-smith-iron")));
    }

    private IEnumerable<ShrineOption> WorkshopOptions(Pilgrim p, EntityUid site)
    {
        if (p.Stage == 0)
        {
            if (!p.Carrying || CanFinishOrder(p, site))
                yield return new ShrineOption(ShrineAction.Work, Loc.GetString(p.Carrying ?
                    "nine-smith-boards" : "nine-smith-ingot"));
            yield break;
        }
        if (p.Stage == 1)
        {
            if (CanHeat(p, site))
                yield return new ShrineOption(ShrineAction.Work, Loc.GetString("nine-smith-heat"));
            if (p.Bracket is not { } piece || Present(piece.Site) && piece.Site != site)
                yield break;
            for (var i = 0; i < 3; i++)
            {
                var state = piece.Links[i];
                yield return new ShrineOption((ShrineAction) ((int) ShrineAction.StrikeLeft + i),
                    Loc.GetString(HammerButtons[i]), Loc.GetString("nine-link-note",
                        ("now", Loc.GetString(LinkNames[state])), ("next", Loc.GetString(LinkNames[(state + 1) % 3]))));
            }
            yield break;
        }

        if (_smithDonors.Contains(p.Vow.Account))
        {
            yield return new ShrineOption(ShrineAction.RepairKits, Loc.GetString("nine-try"),
                Loc.GetString("nine-smith-repeat"));
            yield break;
        }
        yield return new ShrineOption(ShrineAction.RepairKits, Loc.GetString("nine-smith-kits"),
            Loc.GetString("nine-smith-kit-note"));
        yield return new ShrineOption(ShrineAction.ReliefClamps, Loc.GetString("nine-smith-clamps"),
            Loc.GetString(OnProject(site, out _) ? "nine-smith-store-note" : "nine-smith-clamp-note"));
    }
}
