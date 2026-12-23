using System.Linq;
using Content.Shared.Chat;
using Content.Shared.Imperial.Medieval.Plague;
using Robust.Shared.Audio;
using Robust.Shared.Player;

namespace Content.Server.Imperial.Medieval.Plague;

public sealed partial class MedievalPlagueSystem
{
    private void InitializeUi()
    {
        SubscribeLocalEvent<MedievalPlagueGhostComponent, OpenPlagueEvolutionMenuActionEvent>(OnOpenMenu);

        SubscribeNetworkEvent<AddPlaguePointsMessage>(OnAddPoints);
    }

    private void OnOpenMenu(EntityUid uid, MedievalPlagueGhostComponent comp, OpenPlagueEvolutionMenuActionEvent args)
    {
        args.Handled = true;
        var ev = new OpenPlagueMenuMessage(GetState().Symptoms, GetData(), comp.Points);
        RaiseNetworkEvent(ev, uid);
    }

    private void OnAddPoints(AddPlaguePointsMessage args, EntitySessionEventArgs session)
    {
        if (session.SenderSession.AttachedEntity is not { } uid ||
            !TryComp<MedievalPlagueGhostComponent>(uid, out var comp) ||
            args.Points <= 0 || args.Points > comp.Points ||
            !_proto.TryIndex(args.Proto, out var proto) || !proto.Available)
            return;

        var symptoms = GetState().Symptoms;
        if (proto.Required.Any(required => !symptoms.TryGetValue(required, out var requirement) || !requirement.Unlocked))
            return;

        symptoms.TryGetValue(args.Proto, out var data);
        if (data is { Unlocked: true })
            return;

        var cost = proto.GetCost(GetData());
        var remaining = cost - (data?.Points ?? 0);
        if (remaining <= 0)
            return;

        var points = Math.Min(args.Points, remaining);
        if (!TryChangePoints(uid, -points, comp))
            return;

        if (data == null)
        {
            data = new MedievalPlagueSymptomData();
            symptoms.Add(args.Proto, data);
        }

        data.Points += points;
        if (data.Points >= cost)
        {
            data.Unlocked = true;
            DoPrototypeEffects(args.Proto);

            var filter = Filter.Empty().AddWhereAttachedEntity(x => HasComp<MedievalPlagueGhostComponent>(x));
            var msg = Loc.GetString("medieval-plague-symptom-unlocked", ("symptom", Loc.GetString(proto.Name)));

            _audio.PlayGlobal(new SoundPathSpecifier("/Audio/Imperial/Medieval/Plague/slime_node.ogg"), filter, true);
            _chat.ChatMessageToManyFiltered(filter, ChatChannel.Local,
                msg, msg, EntityUid.Invalid, false, true, Color.Crimson);
        }

        UpdateUi();
    }

    private void UpdateUi(EntityUid uid)
    {
        if (!TryComp<MedievalPlagueGhostComponent>(uid, out var comp))
            return;
        if (!_player.TryGetSessionByEntity(uid, out var session))
            return;

        var message = new PopulatePlagueMenuMessage(GetState().Symptoms, GetData(), comp.Points);
        RaiseNetworkEvent(message, session);
    }

    private void UpdateUi()
    {
        var ghosts = EntityManager.AllEntities<MedievalPlagueGhostComponent>();
        var symptoms = GetState().Symptoms;
        var data = GetData();
        foreach (var item in ghosts)
        {
            if (!_player.TryGetSessionByEntity(item, out var session))
                continue;

            var message = new PopulatePlagueMenuMessage(symptoms, data, item.Comp.Points);
            RaiseNetworkEvent(message, session);
        }
    }

    public SummaryPlagueData GetData()
    {
        var ghosts = EntityManager.AllEntities<MedievalPlagueGhostComponent>();
        var symptoms = GetState().Symptoms.Where(x => x.Value.Unlocked).ToArray();
        return new SummaryPlagueData(
            EntityManager.AllEntities<MedievalPlagueInfectedComponent>().Count(),
            symptoms.Select(x => _proto.Index(x.Key).Tier).DefaultIfEmpty(0).Max(),
            (int) Math.Min(ghosts.Sum(x => (long) x.Comp.Points), int.MaxValue),
            symptoms.Length,
            ghosts.Count());
    }
}
