using Content.Shared.DoAfter;
using Content.Shared.Hands;
using Content.Shared.Imperial.Medieval.SkeletonInvasion;
using Content.Shared.Interaction;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server.Imperial.Medieval.SkeletonInvasion;

public sealed partial class SkeletonProgressionSystem
{
    [Dependency] private readonly SharedAudioSystem _sounds = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;

    private void InitializeParts()
    {
        SubscribeLocalEvent<SkullBossStandPartComponent, GotEquippedHandEvent>(OnPickPart);
        SubscribeLocalEvent<MorbiusFieldComponent, InteractUsingEvent>(OnUsePsalm);
        SubscribeLocalEvent<SkullBossStandPartComponent, MorbiusPsalmDoAfterEvent>(OnPsalm);
    }

    private SkullBossStandComponent? GetStand()
    {
        var query = EntityQueryEnumerator<SkullBossStandComponent>();
        return query.MoveNext(out _, out var stand) ? stand : null;
    }

    private bool Needed(EntityUid uid)
    {
        return TryComp<SkullBossStandPartComponent>(uid, out var part) &&
               !part.Installed && !part.Purified && part.Idx is >= 1 and <= 8 &&
               GetStand()?.AttachedParts.ContainsKey(part.Idx) != true;
    }

    private bool TryHeldPart(EntityUid uid, out EntityUid part)
    {
        if (_hands.TryGetActiveItem(uid, out var held) && Needed(held.Value))
        {
            part = held.Value;
            return true;
        }

        part = default;
        _popup.PopupEntity(Loc.GetString("morbius-no-part"), uid, uid);
        return false;
    }

    private bool CarriedBy(EntityUid item, EntityUid owner)
    {
        while (_containers.TryGetContainingContainer(item, out var container))
        {
            if (container.Owner == owner)
                return true;
            item = container.Owner;
        }

        return false;
    }

    private bool CarriesNeededPart(EntityUid owner)
    {
        var parts = EntityQueryEnumerator<SkullBossStandPartComponent>();
        while (parts.MoveNext(out var uid, out _))
        {
            if (CarriedBy(uid, owner) && Needed(uid))
                return true;
        }

        return false;
    }

    private void OnPickPart(Entity<SkullBossStandPartComponent> ent, ref GotEquippedHandEvent args)
    {
        if (!TryComp<MorbiusGiftsComponent>(args.User, out var gifts) ||
            !TryComp<SkeletonProgressionComponent>(args.User, out var progression) ||
            !progression.Upgrades.Contains("BoneChoir"))
            return;

        gifts.Highlight = ent.Comp.Idx;
        gifts.HighlightUntil = _timing.CurTime + gifts.FlashDuration;
        if (GetStand()?.AttachedParts.ContainsKey(ent.Comp.Idx) == true)
            _sounds.PlayGlobal(gifts.Click, Filter.Entities(args.User), true);
    }

    private void MarkCarriedParts(EntityUid owner, MorbiusGiftsComponent gifts)
    {
        var parts = EntityQueryEnumerator<SkullBossStandPartComponent>();
        while (parts.MoveNext(out var uid, out var part))
        {
            if (!part.Installed && CarriedBy(uid, owner))
                Signal(Loc.GetString("morbius-part", ("index", part.Idx)), uid, gifts.TrackingDuration, true, owner);
        }
    }

    private void Signal(string label, EntityUid source, TimeSpan duration, bool track = false, EntityUid? exclude = null)
    {
        var position = _transform.GetMapCoordinates(source);
        var query = EntityQueryEnumerator<MorbiusGiftsComponent>();
        while (query.MoveNext(out var uid, out var gifts))
        {
            if (uid == exclude || !IsAntagonist(uid) ||
                !track && Transform(uid).MapID != position.MapId)
                continue;

            if (track)
                gifts.Signals.RemoveAll(signal => signal.Target == source);
            gifts.Signals.Add(new MorbiusSignal(label, position, _timing.CurTime + duration, track ? source : null));
        }
    }

    private void ClearSeal(SkullBossStandPartComponent part)
    {
        if (part.SealVisual is { } visual)
            QueueDel(visual);
        part.SealVisual = null;
        part.SealOwner = null;
    }

    private bool SealPart(EntityUid owner, MorbiusGiftsComponent gifts)
    {
        if (!TryHeldPart(owner, out var uid))
            return false;

        var part = Comp<SkullBossStandPartComponent>(uid);
        if (part.SealOwner != null && part.SealExpires > _timing.CurTime)
            return false;

        if (TryComp<SkullBossStandPartComponent>(gifts.Seal, out var previous) && previous.SealOwner == owner)
            ClearSeal(previous);

        ClearSeal(part);
        part.SealOwner = owner;
        part.SealExpires = _timing.CurTime + gifts.SealDuration;
        part.SealVisual = Spawn("MorbiusSealVisual", new EntityCoordinates(uid, System.Numerics.Vector2.Zero));
        gifts.Seal = uid;
        return true;
    }

    public void PurificationStarted(EntityUid uid, SkullBossStandPartComponent part)
    {
        var position = _transform.GetMapCoordinates(uid);
        var query = EntityQueryEnumerator<MorbiusGiftsComponent, SkeletonProgressionComponent>();
        while (query.MoveNext(out var follower, out var gifts, out var progression))
        {
            if (!progression.Upgrades.Contains("BitterIncense") ||
                !_transform.GetMapCoordinates(follower).InRange(position, gifts.IncenseRange) ||
                gifts.IncenseCooldowns.GetValueOrDefault(uid) > _timing.CurTime)
                continue;

            gifts.IncenseCooldowns[uid] = _timing.CurTime + gifts.IncenseCooldown;
            gifts.Signals.Add(new MorbiusSignal(Loc.GetString("morbius-incense"), position,
                _timing.CurTime + gifts.IncenseDuration));
        }

        if (part.SealOwner == null)
            return;

        if (part.SealExpires > _timing.CurTime)
            Signal(Loc.GetString("morbius-seal"), uid, part.SealSignalDuration);
        ClearSeal(part);
    }

    private void OnUsePsalm(Entity<MorbiusFieldComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || ent.Comp.Gift != "HollowPsalm" || !IsAntagonist(args.User) ||
            !TryComp<SkullBossStandPartComponent>(args.Used, out var part) || !part.Purified ||
            part.Installed || _rituals.IsRunning(part.Ritual))
            return;

        var ritual = new DoAfterArgs(EntityManager, args.User, ent.Comp.RitualDuration,
            new MorbiusPsalmDoAfterEvent(), args.Used, ent.Owner, args.Used)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };
        args.Handled = _rituals.TryStartDoAfter(ritual, out part.Ritual);
    }

    private void OnPsalm(Entity<SkullBossStandPartComponent> ent, ref MorbiusPsalmDoAfterEvent args)
    {
        if (!TryComp<SkullBossStandPartComponent>(args.Used, out var part) || part.Ritual != args.DoAfter.Id)
            return;

        part.Ritual = null;
        if (args.Cancelled || !TryComp<MorbiusFieldComponent>(args.Target, out var field) ||
            field.Ends <= _timing.CurTime || !IsAntagonist(args.User) ||
            !_hands.IsHolding(args.User, args.Used) || !part.Purified || part.Installed)
            return;

        part.Purified = false;
        _appearance.SetData(ent.Owner, SkullStandPartAppearance.Key, false);
    }

    private void UpdateCompass(EntityUid owner, MorbiusGiftsComponent gifts, SkeletonProgressionComponent progression)
    {
        if (gifts.NextCompass > _timing.CurTime || !TryComp<ActorComponent>(owner, out var actor))
            return;

        gifts.NextCompass = _timing.CurTime + gifts.CompassInterval;
        var lines = new List<string>();
        if (progression.Upgrades.Contains("BoneChoir"))
        {
            var slots = GetStand()?.AttachedParts;
            var symbols = new List<string>();
            for (var index = 1; index <= 8; index++)
            {
                var symbol = slots != null && slots.TryGetValue(index, out var holy) ? holy ? "+" : "×" : "○";
                symbols.Add(gifts.Highlight == index && gifts.HighlightUntil > _timing.CurTime ? $"[{symbol}]" : symbol);
            }
            lines.Add(Loc.GetString("morbius-choir") + "  " + string.Join("  ", symbols));
        }

        gifts.Signals.RemoveAll(s => s.Until <= _timing.CurTime ||
            s.Target is { } target && (!TryComp<SkullBossStandPartComponent>(target, out var part) || part.Installed));
        var origin = _transform.GetMapCoordinates(owner);
        foreach (var signal in gifts.Signals)
        {
            var position = signal.Target is { } target ? _transform.GetMapCoordinates(target) : signal.Position;
            lines.Add(signal.Label + "  " + Direction(origin, position));
        }

        var text = string.Join("\n", lines);
        if (text == gifts.LastCompass)
            return;

        gifts.LastCompass = text;
        RaiseNetworkEvent(new MorbiusCompassEvent(text), actor.PlayerSession);
    }

    private string Direction(MapCoordinates origin, MapCoordinates destination)
    {
        if (origin.MapId != destination.MapId)
            return Loc.GetString("morbius-other-map");

        var delta = destination.Position - origin.Position;
        var index = (int) MathF.Round(MathF.Atan2(delta.Y, delta.X) * 4 / MathF.PI);
        var arrow = "→↗↑↖←↙↓↘"[(index + 8) % 8];
        return $"{arrow} {delta.Length():0.0}";
    }
}
