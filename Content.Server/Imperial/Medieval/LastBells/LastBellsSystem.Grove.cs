using System.Linq;
using Content.Shared.Imperial.Medieval.Artifacts;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Shared.Network;
using Robust.Shared.Utility;
using static Content.Shared.Imperial.Medieval.LastBells.RescueAction;
using MaterialKind = Content.Server.Imperial.Medieval.LastBells.Supply;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    internal enum Offering : byte { Stone, Table, Relic }

    internal sealed class Pledge(Offering gift, NetUserId account, string donor, TimeSpan until)
    {
        public readonly Offering Gift = gift;
        public readonly NetUserId Account = account;
        public readonly string Donor = donor;
        public readonly TimeSpan Until = until;
        public string? Witness;
        public bool Sealed => Witness != null;
        public RescueAction Rite => Gift switch
        {
            Offering.Stone => WitnessStone,
            Offering.Table => WitnessTable,
            _ => WitnessRelic,
        };
    }

    internal sealed class SacredGrove
    {
        public readonly List<Pledge> Gifts = new(2);
        public readonly HashSet<NetUserId> Treated = new();
        public Pledge? At(int station) => station == 1 ? null : Gifts.ElementAtOrDefault(station / 2);
        public int Seals => Gifts.Count(g => g.Sealed);
        public bool Honours(Offering gift) => Gifts.Any(g => g.Sealed && g.Gift == gift);
    }

    private bool MayWitness(Pledge pledge, EntityUid user, NetUserId account) =>
        pledge.Account != account || Now >= pledge.Until ||
        _election.Chosen is { } elected && CurrentVow(user)?.Vow == elected ||
        !People().Any(other => other != user && !HasComp<EvacuatedPassengerComponent>(other));

    private IEnumerable<RescueAction> GroveActions(Project p, int station, EntityUid user,
        NetUserId account, EntityUid? item, MaterialKind? type)
    {
        var grove = p.Grove;
        if (station != 1)
        {
            if (grove.At(station) is { Sealed: false } pending && MayWitness(pending, user, account))
                yield return pending.Rite;
            yield break;
        }

        if (!p.Live && grove.Seals > 0)
            yield return Launch;
        if (grove.Gifts.Count == 2 || grove.Gifts.Count == 1 && !MayWitness(grove.Gifts[0], user, account))
            yield break;

        var first = grove.At(0)?.Gift;
        if (type == MaterialKind.Stone && first != Offering.Stone)
            yield return First;
        if (type == MaterialKind.Food && first != Offering.Table)
            yield return Second;
        if (first != Offering.Relic && item is { } relic && Present(relic) && HasComp<ArtifactComponent>(relic))
            yield return Third;
    }

    private void SealPledge(Project p, int station, EntityUid user)
    {
        var pledge = p.Grove.At(station)!;
        pledge.Witness = FormattedMessage.EscapeText(MetaData(user).EntityName);
        if (pledge.Gift == Offering.Stone)
            p.Reserve += 2;
        if (!p.Live)
            return;
        UpdateLights(p);
        Announce(Loc.GetString("rescue-grove-wide", ("place", Location(p))));
    }

    private void GroveAid(Project p, EntityUid user)
    {
        if (p.Kind != RescueKind.Grove || !p.Live || !p.Grove.Honours(Offering.Table) ||
            Account(user) is not { } account || !p.Grove.Treated.Add(account))
            return;

        var bandage = Spawn("MedievalBeeHoneyBandage", Transform(user).Coordinates);
        _stacks.SetCount(bandage, 1);
        _popup.PopupEntity(Loc.GetString("rescue-grove-aid"), user, user);
    }

    private string GroveStatus(Project p)
    {
        var grove = p.Grove;
        var pending = grove.Gifts.FindIndex(g => !g.Sealed);
        if (pending >= 0)
            return Loc.GetString("rescue-grove-rite", ("station", Station(2 * pending)),
                ("rite", GiftName(grove.Gifts[pending])), ("seconds", Left(grove.Gifts[pending].Until)));
        if (grove.Seals == 0)
            return Loc.GetString("rescue-grove-offer");
        if (grove.Seals == 1)
            return Loc.GetString(p.Live ? "rescue-grove-small" : "rescue-grove-launch",
                ("seconds", Left(grove.Gifts[0].Until)));
        if (!p.Live)
            return Loc.GetString("rescue-launch");
        return _fallen ? Loc.GetString("rescue-guard") : ProjectText(p, "-ready");
    }

    private string GiftName(Pledge pledge) => Loc.GetString(pledge.Gift switch
    {
        Offering.Stone => "rescue-grove-stone",
        Offering.Table => "rescue-grove-table",
        _ => "rescue-grove-relic",
    });

    private string PledgeRecord(Pledge pledge, int station) =>
        Loc.GetString(pledge.Sealed ? "rescue-grove-sealed" : "rescue-grove-waiting",
            ("side", Station(station)), ("gift", GiftName(pledge)), ("donor", pledge.Donor),
            ("witness", pledge.Witness ?? string.Empty));

    private GroveReport? GroveChart(Project p, int station, EntityUid user)
    {
        if (p.Kind != RescueKind.Grove || !p.Tested)
            return null;
        var west = p.Grove.At(0);
        var east = p.Grove.At(2);
        return new GroveReport(station, west == null ? -1 : (int) west.Gift, east == null ? -1 : (int) east.Gift,
            west?.Sealed == true, east?.Sealed == true, p.Live && _fallen, _sheltered.GetValueOrDefault(user) == p,
            _sheltered.Count(pair => pair.Value == p), Room(p));
    }
}
