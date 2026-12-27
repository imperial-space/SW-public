using System.Linq;
using Content.Shared.DetailExaminable;
using Content.Server.Imperial.Medieval.Calendar.Board;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Imperial.Medieval.Factions.Prototypes;
using Content.Shared.GameTicking;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Preferences;
using Content.Shared.Salvage.Expeditions;
using Robust.Server.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.Factions;

public sealed partial class MedievalFactionsSystem
{
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly CalendarBoardSystem _calendarBoard = default!;

    public readonly Dictionary<int, WantedData> WantedList = new();

    private void InitializeWanted()
    {
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRestartCleanup);
    }

    private void OnRestartCleanup(RoundRestartCleanupEvent args)
    {
        WantedList.Clear();
    }

    public void AddWanted(EntityUid uid, string job, string performer, string details, ProtoId<MedievalFactionPrototype> proto)
    {
        if (!TryComp<MedievalFactionMemberComponent>(uid, out var friends))
            return;
        if (WantedList.ContainsKey(friends.MemberID))
            return;
        if (Proto.TryIndex(proto, out var factProto) && factProto.WantedText != null)
        {
            friends.Wanted = new(proto, factProto.WantedText);
            Dirty(uid, friends);
        }

        var profile = BuildProfile(uid);
        if (profile == null)
            return;

        string flavorText = "";
        if (TryComp<DetailExaminableComponent>(uid, out var detailExaminable))
            flavorText = detailExaminable.Content;

        var wanted = new WantedData(profile, job, proto, performer, flavorText, details);
        WantedList.Add(friends.MemberID, wanted);

        _calendarBoard.UpdateAllBoards();

        _action.RemoveAction(uid, friends.FactionMenuActionEntity);
        _ui.CloseUis(uid);
    }

    private HumanoidCharacterProfile? BuildProfile(EntityUid uid)
    {
        if (!TryComp<HumanoidProfileComponent>(uid, out var humanoid))
            return null;

        var hca = EntityManager.System<HumanoidProfileSystem>().CaptureAppearance(uid);

        return new HumanoidCharacterProfile().
                WithCharacterAppearance(hca).
                WithSpecies(humanoid.Species).
                WithSex(humanoid.Sex).
                WithAge(humanoid.Age).
                WithName(Name(uid));
    }

    public void RemoveWanted(EntityUid uid)
    {
        if (!TryComp<MedievalFactionMemberComponent>(uid, out var friends))
            return;
        if (!WantedList.ContainsKey(friends.MemberID))
            return;

        WantedList.Remove(friends.MemberID);

        _calendarBoard.UpdateAllBoards();
    }
}
