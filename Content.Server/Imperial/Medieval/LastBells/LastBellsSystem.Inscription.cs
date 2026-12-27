using System.Linq;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Stacks;
using Robust.Shared.Audio;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    internal (int Warning, int Diversions) WarningReserves => (_earlyWarning, _decoys);

    private bool RegisterHere(Inquiry m, EntityUid site) => m.Shrine == site || !Present(m.Shrine);

    private string InquiryText(Pilgrim p, Inquiry m)
    {
        var lines = new List<string> { Loc.GetString("nine-inquiry", ("room", m.Room)) };
        var routes = RoutesFrom(p.User);
        string Where(EntityUid target) => DirectionsTo(routes.Origin, routes.To(_transform.GetMapCoordinates(target)));
        if (p.Stage == 1)
        {
            for (var i = 0; i < 2; i++)
            {
                var trace = m.Objects[i];
                var description = m.Seen(i) ? m.Hint(i) : Present(trace)
                    ? Where(trace) : Loc.GetString("nine-trace-copy");
                lines.Add(Loc.GetString(i == 0 ? "nine-letter" : "nine-urn", ("text", description)));
            }
            if (m.Found == 3)
                lines.Add(Loc.GetString("nine-match"));
            else if (m.Objects.Where((uid, i) => !m.Seen(i) && Present(uid)).Any())
                lines.Add(Loc.GetString("nine-trace-recall", ("seconds", Left(m.Recall))));
        }
        else
        {
            lines.Add(Epitaph(m));
            lines.Add(Scripture(p.God, "step-2"));
        }
        if (Present(m.Shrine) && !Reach(p.User, m.Shrine))
            lines.Add(Loc.GetString("nine-book-route", ("route", Where(m.Shrine))));
        else if (!Present(m.Shrine))
            lines.Add(Loc.GetString("nine-book-gone"));
        return string.Join("\n", lines);
    }

    private string Epitaph(Inquiry m) => Loc.GetString("nine-epitaph", ("name", m.Name(m.Person)), ("text", m.Epitaph));

    private IEnumerable<ShrineOption> MemorialOptions(Pilgrim p, Inquiry m, EntityUid site)
    {
        if (!RegisterHere(m, site))
            yield break;
        if (p.Stage == 1)
        {
            if (m.Found != 3)
            {
                for (var i = 0; i < 2; i++)
                    if (!m.Seen(i) && !Present(m.Objects[i]))
                        yield return new ShrineOption(i == 0 ? ShrineAction.TraceTool : ShrineAction.TraceSeal,
                            Loc.GetString(i == 0 ? "nine-copy-letter" : "nine-copy-urn"));
                yield break;
            }
            for (var i = 0; i < m.Order.Length; i++)
            {
                var person = m.Order[i];
                yield return new ShrineOption((ShrineAction) ((int) ShrineAction.WriteA + i),
                    m.Name(person), m.Description(person));
            }
            yield break;
        }

        if (p.Stage != 2)
            yield break;
        yield return new ShrineOption(ShrineAction.Toll, Loc.GetString("nine-toll"),
            MemorialBenefit(p, RiteEffect(p, site, ShrineAction.Toll)));
        if (OnProject(site, out _) && !_memorialDonors.Contains(p.Vow.Account))
            yield return new ShrineOption(ShrineAction.Warn, Loc.GetString("nine-warn"),
                MemorialBenefit(p, RiteEffect(p, site, ShrineAction.Warn)));
    }

    private StoryEffect? RiteEffect(Pilgrim p, EntityUid site, ShrineAction action) =>
        !_memorialDonors.Contains(p.Vow.Account) && OnProject(site, out var project)
            ? EffectiveStoryGift(project!, action == ShrineAction.Warn ? StoryEffect.Lookout : StoryEffect.Decoy)
            : null;

    private string MemorialBenefit(Pilgrim p, StoryEffect? effect) =>
        effect != null ? Loc.GetString("story-gift-" + effect) :
            Loc.GetString(_memorialDonors.Contains(p.Vow.Account) ? "nine-remembered" : "nine-local-rite");

    private string MemorialQuestion(Pilgrim p, Inquiry m, ShrineAction action, EntityUid site, StoryEffect? effect)
    {
        if (action is ShrineAction.Toll or ShrineAction.Warn)
        {
            if (RiteEffect(p, site, action) != effect)
                return Loc.GetString("nine-bells-changed");
            return Loc.GetString("nine-bury", ("name", m.Name(m.Person)), ("gift", MemorialBenefit(p, effect)));
        }
        var person = m.Order[(int) action - (int) ShrineAction.WriteA];
        return Loc.GetString("nine-engrave", ("name", m.Name(person)), ("details", m.Description(person)),
            ("first", m.Hint(0)), ("second", m.Hint(1)));
    }

    internal bool MemorialAction(Pilgrim p, EntityUid site, ShrineAction action)
    {
        if (CurrentVow(p.User) != p || p is not { God: Patron.Morbius, Inquiry: { } m } ||
            p.Vow.Passed || !Reach(p.User, site) || !HasComp<NineShrineComponent>(site) ||
            !MemorialOptions(p, m, site).Any(o => o.Action == action))
            return false;
        if (action is ShrineAction.TraceTool or ShrineAction.TraceSeal)
        {
            m.Shrine = site;
            RegisterTrace(p, m, action == ShrineAction.TraceTool ? 0 : 1);
            return true;
        }
        if (p.Stage == 1)
        {
            var choice = m.Order[(int) action - (int) ShrineAction.WriteA];
            if (choice != m.Person)
            {
                // A failed rubbing smudges the mismatched line. Never consume a wrong offering.
                var lost = choice / 2 == m.Person / 2 ? 1 : 0;
                m.Found &= ~(1 << lost);
                _audio.PlayPvs(new SoundPathSpecifier("/Audio/Imperial/Medieval/gate_knock.ogg"), p.User);
                Notice(p, Loc.GetString(lost == 0 ? "nine-wrong-letter" : "nine-wrong-seal"));
                return true;
            }
            if (!Offer(p, Supply.Stone))
                return false;
            m.Shrine = site;
            RemoveTraces(m);
            CompleteDeed(p, site);
            return true;
        }

        if (_hands.GetActiveItem(p.User) is not { } item || !Present(item) ||
            CompOrNull<StackComponent>(item)?.StackTypeId != "MedievalLeather1" &&
            MetaData(item).EntityPrototype?.ID is not ("MedievalLootMeat" or "MedievalIngotSilver") ||
            !ConsumeGift(item))
            return false;

        if (_memorialDonors.Add(p.Vow.Account))
        {
            _named.Add((m.District.ID, m.Person));
            if (m.Assisted)
                _assistedMemorials++;
            var line = Epitaph(m);
            WriteEpitaph(site, line);
            var grave = _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(site), 3)
                .FirstOrDefault(uid => Present(uid) && HasComp<VotiveStoneComponent>(uid));
            if (Present(grave))
                WriteEpitaph(grave, line);
            if (OnProject(site, out var project))
            {
                var effect = action == ShrineAction.Warn ? StoryEffect.Lookout : StoryEffect.Decoy;
                Notice(p, ApplyStoryEffect(project!, m.District.ID, p.User, effect, 1));
            }
            else
            {
                SingleDressing(Transform(site).Coordinates);
                Notice(p, Loc.GetString("nine-local-rite"));
            }
            Notice(p, line);
        }
        p.Inquiry = null;
        FinishDeed(p, site);
        return true;
    }

    private void WriteEpitaph(EntityUid place, string line)
    {
        if (!_inscriptions.TryGetValue(place, out var entries))
            _inscriptions[place] = entries = new List<string>();
        entries.Add(line);
    }
}
