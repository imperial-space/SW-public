using System;
using System.Collections.Generic;
using Content.Server.Polymorph.Components;
using Content.Shared.Damage;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Humanoid;
using Content.Shared.Imperial.Medieval.Lycantropy;
using Content.Shared.Imperial.Medieval.Perfume;
using Content.Shared.Mobs.Components;
using Content.Shared.Polymorph;
using Robust.Shared.Player;

namespace Content.Server.Imperial.Medieval.Lycantropy;

public sealed partial class LycantropySystem
{
    private const float HostileDamageThreshold = 250f;
    private static readonly TimeSpan HostileDuration = TimeSpan.FromMinutes(10);

    private readonly Dictionary<EntityUid, (float Damage, TimeSpan ExpiresAt)> _hostileDamage = new();
    private readonly List<EntityUid> _hostileDamageToRemove = new();
    private readonly List<EntityUid> _hostileCompToRemove = new();

    private void InitializeHostile()
    {
        SubscribeLocalEvent<LycantropyComponent, DamageChangedEvent>(OnLycanHostileDamage);
        SubscribeLocalEvent<WerewolfComponent, DamageChangedEvent>(OnWerewolfHostileDamage);

        SubscribeLocalEvent<LycantropyHostileComponent, ExaminedEvent>(OnHostileExamined);
        SubscribeLocalEvent<LycantropyHostileComponent, PolymorphedEvent>(OnHostilePolymorphed);
    }

    private void CleanupHostile()
    {
        _hostileDamage.Clear();
        _hostileDamageToRemove.Clear();
        _hostileCompToRemove.Clear();
    }

    private void UpdateHostile(TimeSpan curTime)
    {
        _hostileCompToRemove.Clear();
        var query = EntityQueryEnumerator<LycantropyHostileComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (TerminatingOrDeleted(uid) || curTime >= comp.ExpiresAt)
                _hostileCompToRemove.Add(uid);
        }

        foreach (var uid in _hostileCompToRemove)
        {
            RemCompDeferred<LycantropyHostileComponent>(uid);
        }

        if (_hostileDamage.Count == 0)
            return;

        _hostileDamageToRemove.Clear();
        foreach (var (uid, data) in _hostileDamage)
        {
            if (TerminatingOrDeleted(uid) || curTime >= data.ExpiresAt)
                _hostileDamageToRemove.Add(uid);
        }

        foreach (var uid in _hostileDamageToRemove)
        {
            _hostileDamage.Remove(uid);
        }
    }

    private void OnLycanHostileDamage(EntityUid uid, LycantropyComponent comp, DamageChangedEvent args)
        => RecordHostileDamage(uid, args);

    private void OnWerewolfHostileDamage(EntityUid uid, WerewolfComponent comp, DamageChangedEvent args)
        => RecordHostileDamage(uid, args);

    public void RecordHostileDamage(EntityUid victim, DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.DamageDelta == null || args.Origin is not { } origin)
            return;

        if (TerminatingOrDeleted(origin) || TerminatingOrDeleted(victim))
            return;

        var attackerRoot = ResolveHostileRoot(origin);
        var victimRoot = ResolveHostileRoot(victim);
        if (attackerRoot == victimRoot)
            return;

        if (!IsTrackableHostileAttacker(origin, attackerRoot))
            return;

        var dealt = 0f;
        foreach (var amount in args.DamageDelta.DamageDict.Values)
        {
            if (amount > FixedPoint2.Zero)
                dealt += amount.Float();
        }

        if (dealt <= 0f)
            return;

        var now = _timing.CurTime;
        var currentDamage = 0f;
        if (_hostileDamage.TryGetValue(attackerRoot, out var entry) && now < entry.ExpiresAt)
            currentDamage = entry.Damage;

        var totalDamage = currentDamage + dealt;
        var expiresAt = now + HostileDuration;
        _hostileDamage[attackerRoot] = (totalDamage, expiresAt);

        if (totalDamage >= HostileDamageThreshold ||
            HasComp<LycantropyHostileComponent>(origin) ||
            HasComp<LycantropyHostileComponent>(attackerRoot))
        {
            ApplyHostileStatus(origin, expiresAt);
            if (attackerRoot != origin)
                ApplyHostileStatus(attackerRoot, expiresAt);
        }
    }

    private void ApplyHostileStatus(EntityUid uid, TimeSpan expiresAt)
    {
        if (TerminatingOrDeleted(uid))
            return;

        var comp = EnsureComp<LycantropyHostileComponent>(uid);
        comp.ExpiresAt = expiresAt;
    }

    private EntityUid ResolveHostileRoot(EntityUid uid)
    {
        if (TryComp<PolymorphedEntityComponent>(uid, out var poly) &&
            poly.Parent is { } parent &&
            !TerminatingOrDeleted(parent))
        {
            return parent;
        }

        return uid;
    }

    private bool IsTrackableHostileAttacker(EntityUid origin, EntityUid root)
    {
        if (!HasComp<MobStateComponent>(root))
            return false;

        return HasComp<HumanoidAppearanceComponent>(root) ||
               HasComp<LycantropyComponent>(root) ||
               HasComp<WerewolfComponent>(origin) ||
               HasComp<LycantropyProgenitorComponent>(root) ||
               HasComp<ActorComponent>(origin) ||
               HasComp<ActorComponent>(root);
    }

    private bool IsHostileViewer(EntityUid viewer)
    {
        return HasComp<LycantropyComponent>(viewer) ||
               HasComp<WerewolfComponent>(viewer) ||
               HasComp<LycantropyProgenitorComponent>(viewer);
    }

    private void OnHostileExamined(EntityUid uid, LycantropyHostileComponent comp, ExaminedEvent args)
    {
        if (_timing.CurTime >= comp.ExpiresAt)
            return;

        if (!IsHostileViewer(args.Examiner))
            return;

        if (HasActivePerfumeScent(uid))
            return;

        args.PushMarkup(Loc.GetString("examine-lycantropy-hostile-blood-smell"));
    }

    private bool HasActivePerfumeScent(EntityUid uid)
    {
        if (!TryComp<PerfumeTargetComponent>(uid, out var perfume) || perfume.Scents.Count == 0)
            return false;

        foreach (var scent in perfume.Scents.Values)
        {
            if (scent.Duration > TimeSpan.Zero)
                return true;
        }

        return false;
    }

    private void OnHostilePolymorphed(EntityUid uid, LycantropyHostileComponent comp, ref PolymorphedEvent args)
    {
        if (TerminatingOrDeleted(args.NewEntity))
            return;

        if (_timing.CurTime >= comp.ExpiresAt)
        {
            RemCompDeferred<LycantropyHostileComponent>(args.NewEntity);
            return;
        }

        ApplyHostileStatus(args.NewEntity, comp.ExpiresAt);
    }
}
