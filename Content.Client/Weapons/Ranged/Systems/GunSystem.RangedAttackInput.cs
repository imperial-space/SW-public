using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.CombatMode;
using Content.Shared.Input;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Input.Binding;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Client.Weapons.Ranged.Systems;

public sealed partial class GunSystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;

    private void InitializeRangedAttackInput()
    {
        CommandBinds.Builder
            .Bind(ContentKeyFunctions.RangedAttack, InputCmdHandler.FromDelegate(OnRangedAttackKey))
            .Register<GunSystem>();
    }

    public override void Shutdown()
    {
        CommandBinds.Unregister<GunSystem>();
        base.Shutdown();
    }

    private void OnRangedAttackKey(ICommonSession? session)
    {
        if (!Timing.IsFirstTimePredicted || session?.AttachedEntity is not { } user)
            return;
        if (!TryComp<CombatModeComponent>(user, out var combat) || !combat.IsInCombatMode)
            return;

        // A dedicated intrinsic shot remains accessible while holding another weapon.
        if (!TryComp<RangedAttackInputComponent>(user, out var input))
        {
            if (!TryGetGun(user, out var held, out _) || !TryComp(held, out input))
                return;
        }

        if (_actions.GetAction(input.ActionEntity) is not { } action || !_actions.ValidAction(action))
            return;

        var mouse = _eyeManager.PixelToMap(_inputManager.MouseScreenPosition);
        if (mouse.MapId == MapId.Nullspace)
            return;

        var coordinates = TransformSystem.ToCoordinates(user, mouse);
        if (!TryComp<WorldTargetActionComponent>(action, out var target) ||
            !_actions.ValidateWorldTarget(user, coordinates, (action, target)))
            return;

        RaisePredictiveEvent(new RequestPerformActionEvent(GetNetEntity(action), GetNetCoordinates(coordinates))
        {
            InputTick = Timing.CurTick,
        });
    }
}
