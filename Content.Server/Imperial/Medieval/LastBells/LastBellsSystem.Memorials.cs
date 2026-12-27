using System.Linq;
using Content.Server.GameTicking;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Robust.Shared.Audio;
using Robust.Shared.Localization;
using Robust.Shared.Network;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class MemorialTraceComponent : Component
{
    internal EntityUid Keeper;
    internal int Index;
}

public sealed partial class LastBellsSystem
{
    // Each work object belongs to two people, as does each seal. Only the pair is unique.
    internal sealed class Inquiry(ILocalizationManager loc, StoryMemoryPrototype district, EntityUid shrine,
        int person, TimeSpan recall)
    {
        public readonly StoryMemoryPrototype District = district;
        public EntityUid Shrine = shrine;
        public readonly int Person = person;
        public readonly int[] Seals = Enumerable.Range(0, 8).ToArray();
        public readonly int[] Order = [0, 1, 2, 3];
        public readonly EntityUid[] Objects = new EntityUid[2];
        public readonly TimeSpan Recall = recall;
        public bool Assisted;
        public int Found;
        public bool Seen(int index) => (Found & (1 << index)) != 0;
        public int Seal(int person) => Seals[person % 2];
        public string Name(int person) => loc.GetString($"nine-name-{District.ID}-{person}");
        public string Epitaph => loc.GetString($"nine-life-{District.ID}-{Person}");
        public string Room => loc.GetString("memory-room-" + District.ID);
        public string Description(int person) => loc.GetString("nine-record",
            ("tool", loc.GetString("ent-" + District.Objects[person / 2].Id)),
            ("seal", loc.GetString("nine-signet-" + Seal(person))));
        public string Hint(int index) => loc.GetString(index == 0 ?
            $"nine-work-{District.ID}-{Person / 2}" : "nine-imprint-" + Seal(Person));
    }

    private readonly HashSet<NetUserId> _memorialDonors = new();
    private readonly HashSet<(string District, int Person)> _named = new();
    private readonly Dictionary<EntityUid, List<string>> _inscriptions = new();
    private int _assistedMemorials;

    private void InitializeMemorials()
    {
        SubscribeLocalEvent<MemorialTraceComponent, ActivateInWorldEvent>((Entity<MemorialTraceComponent> trace,
            ref ActivateInWorldEvent ev) =>
        {
            if (!ev.Handled)
                ev.Handled = TakeTrace(ev.User, trace.Owner);
        });
        SubscribeLocalEvent<MemorialTraceComponent, InteractUsingEvent>((Entity<MemorialTraceComponent> trace,
            ref InteractUsingEvent ev) =>
        {
            if (!ev.Handled && ev.Used == _hands.GetActiveItem(ev.User))
                ev.Handled = TakeTrace(ev.User, trace.Owner);
        });
        SubscribeLocalEvent<MemorialTraceComponent, ExaminedEvent>((uid, comp, ev) =>
        {
            if (Present(comp.Keeper) && _pilgrims.TryGetValue(comp.Keeper, out var owner) &&
                owner.Inquiry?.Objects[comp.Index] == uid)
                ev.PushText(Loc.GetString("nine-trace-owner", ("name", GuestName(comp.Keeper)),
                    ("room", owner.Inquiry.Room)));
        });
        SubscribeLocalEvent<VotiveStoneComponent, ExaminedEvent>((uid, _, ev) =>
        {
            if (_inscriptions.TryGetValue(uid, out var lines))
                foreach (var line in lines.TakeLast(3))
                    ev.PushText(line);
        });
    }

    private void ResetMemorials()
    {
        _inscriptions.Clear();
        _memorialDonors.Clear();
        _named.Clear();
        _assistedMemorials = 0;
    }

    private void MemorialSummary(RoundEndTextAppendEvent args)
    {
        if (_memorialDonors.Count != 0)
            args.AddLine(Loc.GetString("nine-memorial-summary",
                ("count", _memorialDonors.Count), ("help", _assistedMemorials)));
    }

    private Inquiry? ChooseInquiry(Pilgrim p, EntityUid site)
    {
        var story = _stories.GetValueOrDefault(p.Vow.Account)?.Active;
        var districts = _prototypes.EnumeratePrototypes<StoryMemoryPrototype>()
            .Where(d => d.MemorialRegister && d.Objects.Count >= 2).ToArray();
        if (districts.Length == 0)
            return null;
        var occupied = _pilgrims.Values.Select(v => v.Inquiry).OfType<Inquiry>()
            .Select(m => (m.District.ID, m.Person)).ToHashSet();
        var pick = districts.SelectMany(d => Enumerable.Range(0, 4).Select(n => (Book: d, Person: n)))
            .OrderBy(x => occupied.Contains((x.Book.ID, x.Person)))
            .ThenBy(x => _named.Contains((x.Book.ID, x.Person)))
            .ThenByDescending(x => story?.Kind.District.Id == x.Book.ID)
            .ThenByDescending(x => OpenRoads.Any(b => b.Kind.ID == x.Book.ID))
            .ThenBy(_ => _random.Next()).First();
        var inquiry = new Inquiry(Loc, pick.Book, site, pick.Person, Now + Seconds(90));
        var random = new Random(_random.Next());
        random.Shuffle(inquiry.Order);
        random.Shuffle(inquiry.Seals);
        return inquiry;
    }

    private EntityUid NearestBook(EntityUid user)
    {
        var routes = RoutesFrom(user);
        return Actors<NineShrineComponent>().Where(s => Present(s.Uid))
            .Select(s => (s.Uid, Path: routes.To(_transform.GetMapCoordinates(s.Uid))))
            .Where(s => s.Path != null).OrderBy(s => s.Path!.Value.Cost)
            .Select(s => s.Uid).FirstOrDefault();
    }

    private void BeginInquiry(Pilgrim p, EntityUid source)
    {
        if (CurrentVow(p.User) != p || p is not { God: Patron.Morbius, Stage: 0 } || !Reach(p.User, source))
            return;
        var grave = HasComp<VotiveStoneComponent>(source);
        if (!grave && (!HasComp<HumanoidAppearanceComponent>(source) || !_mobs.IsDead(source)))
            return;
        var book = NearestBook(p.User);
        if (!Present(book) || ChooseInquiry(p, book) is not { } m)
        {
            Notice(p, Loc.GetString("nine-no-register"));
            return;
        }

        // A body bears a letter about a missing person. Never rename, move or consume the body.
        p.Inquiry = m;
        if (!grave)
            m.Found |= 1;
        if (CanUseTestimony(p, m))
            m.Found |= 2;
        if (m.Found != 3 && OnProject(book, out var project) && FindClueSite(project!, true) is { } spots)
        {
            for (var i = 0; i < 2; i++)
            {
                if (m.Seen(i))
                    continue;
                var uid = Spawn(i == 0 ? "MedievalMemorialLetter" : "MedievalMemorialUrn", spots[i * 2]);
                var trace = Comp<MemorialTraceComponent>(uid);
                trace.Keeper = p.User;
                trace.Index = i;
                m.Objects[i] = uid;
            }
        }
        CompleteDeed(p, source);
        if (!grave)
            Notice(p, Loc.GetString("nine-found-letter"));
        if (m.Seen(1))
            Notice(p, Loc.GetString("nine-used-testimony"));
    }

    private bool CanUseTestimony(Pilgrim p, Inquiry m) =>
        _stories.GetValueOrDefault(p.Vow.Account)?.Active is { } story &&
        story.Kind.District.Id == m.District.ID &&
        (story.Recalled == 2 || Present(story.Evidence) && _hands.IsHolding(p.User, story.Evidence));

    internal bool TakeTrace(EntityUid user, EntityUid target)
    {
        if (!Reach(user, target) || !TryComp<MemorialTraceComponent>(target, out var clue) ||
            Account(user) is not { } account || _evacuated.Contains(account) ||
            CurrentVow(clue.Keeper) is not { Stage: 1, Inquiry: { } m } p ||
            m.Objects[clue.Index] != target || m.Seen(clue.Index))
            return false;
        if (account != p.Vow.Account)
        {
            m.Assisted = true;
            TellGuest(user, Loc.GetString("nine-trace-help", ("name", GuestName(p.User)), ("hint", m.Hint(clue.Index))));
        }
        RegisterTrace(p, m, clue.Index);
        return true;
    }

    private void RegisterTrace(Pilgrim p, Inquiry m, int index)
    {
        m.Found |= 1 << index;
        ResetOathPrompt(p);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Imperial/Medieval/scroll_use.ogg"), p.User);
        Notice(p, StepText(p));
    }

    private void RemoveTraces(Inquiry? m)
    {
        if (m == null)
            return;
        for (var i = 0; i < m.Objects.Length; i++)
        {
            var uid = m.Objects[i];
            m.Objects[i] = default;
            if (Present(uid))
                QueueDel(uid);
        }
    }

    private void TickInquiry(Pilgrim p, Inquiry m)
    {
        if (p.Stage != 1)
            return;
        if ((m.Objects[0].IsValid() || m.Objects[1].IsValid()) &&
            (_evacuated.Contains(p.Vow.Account) || m.Recall <= Now || !Present(m.Shrine)))
            RemoveTraces(m);
        if (!m.Seen(1) && Eligible(p.Vow) && CanUseTestimony(p, m))
        {
            Notice(p, Loc.GetString("nine-used-testimony"));
            RegisterTrace(p, m, 1);
        }
    }
}
