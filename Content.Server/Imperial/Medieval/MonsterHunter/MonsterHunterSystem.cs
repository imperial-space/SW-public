using System;
using System.Collections.Generic;
using System.Linq;
using Content.Server.Humanoid;
using Content.Server.Imperial.Medieval.Skills;
using Content.Server.Imperial.Medieval.TTS;
using Content.Server.Preferences.Managers;
using Content.Shared.Humanoid;
using Content.Shared.Imperial.Medieval.MonsterHunter;
using Content.Shared.Imperial.Medieval.Skills;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Objectives.Components;
using Content.Shared.Preferences;
using Content.Shared.Weapons.Melee.Components;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server.Imperial.Medieval.MonsterHunter;

public sealed class MonsterHunterSystem : EntitySystem
{
    [Dependency] private readonly HumanoidAppearanceSystem _humanoidAppearance = default!;
    [Dependency] private readonly MetaDataSystem _metadata = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly IServerPreferencesManager _preferences = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SkillsSystem _skills = default!;
    [Dependency] private readonly MedievalTtsSystem _tts = default!;

    private readonly Queue<EntityUid> _pendingSkillEnforcement = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MonsterHunterComponent, MapInitEvent>(OnHunterMapInit);
        SubscribeLocalEvent<MonsterHunterComponent, MindAddedMessage>(OnHunterMindAdded);
        SubscribeLocalEvent<MonsterHunterComponent, PlayerAttachedEvent>(OnHunterAttached);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var count = _pendingSkillEnforcement.Count;
        for (var i = 0; i < count; i++)
        {
            var uid = _pendingSkillEnforcement.Dequeue();
            if (TerminatingOrDeleted(uid) || !TryComp<MonsterHunterComponent>(uid, out var comp))
                continue;

            EnsureMinimumStartingSkills(uid, comp);
            ClearGenericObjectives(uid);
        }
    }

    private void OnHunterMapInit(EntityUid uid, MonsterHunterComponent component, MapInitEvent args)
    {
        RemoveStandardObjectiveComponents(uid);
        EnsureMinimumStartingSkills(uid, component);
    }

    private void OnHunterMindAdded(EntityUid uid, MonsterHunterComponent component, MindAddedMessage args)
    {
        RemoveStandardObjectiveComponents(uid);
        ClearGenericObjectives(uid, args.Mind);
        _pendingSkillEnforcement.Enqueue(uid);
    }

    private void OnHunterAttached(EntityUid uid, MonsterHunterComponent component, PlayerAttachedEvent args)
    {
        RemoveStandardObjectiveComponents(uid);
        ClearGenericObjectives(uid);
        EnsureMinimumStartingSkills(uid, component);
        _pendingSkillEnforcement.Enqueue(uid);

        if (component.ProfileApplied)
            return;

        if (!TryComp<HumanoidAppearanceComponent>(uid, out var humanoid))
            return;

        var profile = GetSavedOrRandomProfile(args.Player.UserId, out var randomProfile);
        var appearance = HumanoidCharacterAppearance.EnsureValid(profile.Appearance, humanoid.Species, profile.Sex);
        var hunterProfile = profile
            .WithSpecies(humanoid.Species)
            .WithCharacterAppearance(appearance);

        _metadata.SetEntityName(uid, hunterProfile.Name);
        if (_mind.TryGetMind(uid, out var mindUid, out var mind) ||
            _mind.TryGetMind(args.Player, out mindUid, out mind))
        {
            mind.CharacterName = hunterProfile.Name;
            Dirty(mindUid, mind);
        }

        _humanoidAppearance.LoadProfile(uid, hunterProfile, humanoid);
        _tts.ApplyProfileVoice(uid, profile, randomProfile);
        component.ProfileApplied = true;
    }

    private void EnsureMinimumStartingSkills(EntityUid uid, MonsterHunterComponent component)
    {
        if (component.MinimumStartingSkills.Count == 0)
            return;

        var skillsComp = EnsureComp<SkillsComponent>(uid);
        var needsUpdate = false;
        var merged = new Dictionary<string, int>(skillsComp.Levels);

        foreach (var (skillId, minLevel) in component.MinimumStartingSkills)
        {
            if (merged.GetValueOrDefault(skillId, 10) < minLevel)
            {
                merged[skillId] = minLevel;
                needsUpdate = true;
            }
        }

        if (needsUpdate || !HasComp<MeleeThrowOnHitComponent>(uid))
            _skills.ApplySkills(uid, merged);
    }

    private void RemoveStandardObjectiveComponents(EntityUid uid)
    {
        RemCompDeferred<GiveItemObjectiveComponent>(uid);
        RemCompDeferred<MoneyCollectorComponent>(uid);
    }

    private void ClearGenericObjectives(EntityUid uid, EntityUid? mindUidOverride = null)
    {
        EntityUid mindUid;
        MindComponent? mind;

        if (_mind.TryGetMind(uid, out var foundMindUid, out var foundMind))
        {
            mindUid = foundMindUid;
            mind = foundMind;
        }
        else if (mindUidOverride is { } overrideUid && TryComp(overrideUid, out foundMind))
        {
            mindUid = overrideUid;
            mind = foundMind;
        }
        else
        {
            return;
        }

        for (var i = mind.Objectives.Count - 1; i >= 0; i--)
        {
            var objective = mind.Objectives[i];
            if (TryComp<ObjectiveComponent>(objective, out var objComp) &&
                objComp.LocIssuer == "medieval")
            {
                _mind.TryRemoveObjective(mindUid, mind, i);
            }
        }
    }

    private HumanoidCharacterProfile GetSavedOrRandomProfile(NetUserId userId, out bool randomProfile)
    {
        if (_preferences.TryGetCachedPreferences(userId, out var preferences))
        {
            var profiles = preferences.Characters.Values
                .OfType<HumanoidCharacterProfile>()
                .Where(profile => !string.IsNullOrWhiteSpace(profile.Name))
                .ToList();

            if (profiles.Count > 0)
            {
                randomProfile = false;
                return _random.Pick(profiles);
            }
        }

        randomProfile = true;
        return HumanoidCharacterProfile.RandomWithSpecies();
    }
}
