using Content.Client.Weapons.Melee;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.CombatMode;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.CombatSkills;
using Content.Shared.Imperial.Medieval.Poise.MeleeLockOn;
using Content.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.CombatSkills;

public sealed class CombatSkillInputSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly MeleeWeaponSystem _melee = default!;
    [Dependency] private readonly MeleeLockOnSystem _lockOn = default!;

    public override void Initialize()
    {
        CommandBinds.Builder
            .Bind(ContentKeyFunctions.MedievalCombatSkill1, new PointerInputCmdHandler(OnPrimary))
            .Bind(ContentKeyFunctions.MedievalCombatSkill2, new PointerInputCmdHandler(OnSecondary))
            .Register<CombatSkillInputSystem>();
    }

    public override void Shutdown()
    {
        CommandBinds.Unregister<CombatSkillInputSystem>();
        base.Shutdown();
    }

    private bool OnPrimary(ICommonSession? session, EntityCoordinates coords, EntityUid target)
        => TryUse(session, coords, 1);

    private bool OnSecondary(ICommonSession? session, EntityCoordinates coords, EntityUid target)
        => TryUse(session, coords, 2);

    private bool TryUse(ICommonSession? session, EntityCoordinates coords, int slot)
    {
        if (session?.AttachedEntity is not { } user || !_combat.IsInCombatMode(user))
            return false; // preserve examine and ordinary interactions outside combat
        if (!_timing.IsFirstTimePredicted)
            return true;

        // Consume modified combat clicks even for an empty slot or a rejected action.
        _melee.SuppressTargetingMousePress();
        if (_lockOn.IsTargeting(user) || _hands.GetActiveItem(user) is not { } weapon ||
            !TryComp<CombatSkillComponent>(weapon, out var skills))
            return true;
        var id = slot == 1 ? skills.PrimaryActionEntity : skills.SecondaryActionEntity;
        if (_actions.GetAction(id) is not { } action || !_actions.ValidAction(action))
            return true;

        RequestPerformActionEvent request;
        if (TryComp<WorldTargetActionComponent>(action, out var world))
        {
            if (!coords.IsValid(EntityManager) || !_actions.ValidateWorldTarget(user, coords, (action, world)))
                return true;
            request = new RequestPerformActionEvent(GetNetEntity(action), GetNetCoordinates(coords));
        }
        else if (HasComp<InstantActionComponent>(action))
            request = new RequestPerformActionEvent(GetNetEntity(action));
        else
            return true;

        request.InputTick = _timing.CurTick;
        RaisePredictiveEvent(request);
        return true;
    }
}
