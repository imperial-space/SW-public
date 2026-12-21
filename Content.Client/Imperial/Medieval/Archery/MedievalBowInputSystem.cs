using Content.Client.Projectiles;
using Content.Shared.CombatMode;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Archery;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Input;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.Archery;

public sealed class MedievalBowInputSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly InputSystem _inputSystem = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly IEyeManager _eye = default!;
    [Dependency] private readonly IInputManager _input = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ProjectilePredictionSystem _prediction = default!;

    private bool _wasPrimaryDown;
    private bool _wasSecondaryDown;
    private (NetEntity Bow, GameTick ShotInputTick, GameTick FireTick, BowAimSample Aim)? _serverShot;
    private PredictedBowLaunchEvent? _predictedShot;
    private (NetEntity Bow, GameTick InputTick)? _lastLaunch;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesOutsidePrediction = true;
        UpdatesBefore.Add(typeof(AdvancedAttackSystem));
        SubscribeNetworkEvent<BowShotQueuedEvent>(OnShotQueued);
        SubscribeLocalEvent<MedievalBowChargeComponent, AfterAutoHandleStateEvent>(OnBowState);
        SubscribeLocalEvent<RangedAttackWindupComponent, AfterAutoHandleStateEvent>(OnRangedWindupState);
        SubscribeLocalEvent<PredictedBowLaunchEvent>(OnPredictedLaunch);
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(_ => ClearShot());
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => ClearShot());
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (!_timing.IsFirstTimePredicted)
            return;

        var primaryDown = _inputSystem.CmdStates.GetState(EngineKeyFunctions.Use) == BoundKeyState.Down;
        var primaryPressed = primaryDown && !_wasPrimaryDown;
        _wasPrimaryDown = primaryDown;

        var secondaryDown = _inputSystem.CmdStates.GetState(EngineKeyFunctions.UseSecondary) == BoundKeyState.Down;
        var justPressed = secondaryDown && !_wasSecondaryDown;
        var justReleased = !secondaryDown && _wasSecondaryDown;
        _wasSecondaryDown = secondaryDown;

        if (_player.LocalEntity is not { } user || !_combat.IsInStandardCombat(user))
            return;

        if (CompOrNull<RangedAttackWindupComponent>(user)?.Pending is { } intrinsic)
        {
            UpdateQueuedAim(user, user, intrinsic.InputTick, intrinsic.ReleaseTick, intrinsic.Aim);
            return;
        }

        if (!_hands.TryGetActiveItem(user, out var bow) ||
            !TryComp<MedievalBowChargeComponent>(bow, out var charge))
            return;

        if (charge.QueuedShot is { } shot && charge.ChargingUser == user)
        {
            UpdateQueuedAim(user, bow.Value, shot.InputTick, shot.FireTick, shot.Aim);
            return;
        }

        if (charge.Crossbow)
        {
            if (TryComp<GunComponent>(bow, out var gun) && (gun.UseKey ? primaryPressed : justPressed) &&
                ReadAim(user) is { } shotAim)
                RaisePredictiveEvent(new MedievalBowChargeRelease(GetNetEntity(bow.Value), Transform(user).MapID, shotAim));
            return;
        }

        if (justPressed)
            RaisePredictiveEvent(new MedievalBowChargeStart(GetNetEntity(bow.Value)));
        else if (justReleased)
        {
            var netBow = GetNetEntity(bow.Value);
            if (ReadAim(user) is { } aim)
                RaisePredictiveEvent(new MedievalBowChargeRelease(netBow, Transform(user).MapID, aim));
            else
                RaisePredictiveEvent(new MedievalBowChargeCancel(netBow));
        }
    }

    private void UpdateQueuedAim(EntityUid user, EntityUid weapon, GameTick inputTick, GameTick releaseTick, BowAimSample previous)
    {
        var netWeapon = GetNetEntity(weapon);
        if (_lastLaunch == (netWeapon, inputTick) || _timing.CurTick <= previous.InputTick ||
            _timing.CurTick > releaseTick)
            return;

        if (ReadAim(user) is { } aim && aim.Direction != previous.Direction)
            RaisePredictiveEvent(new BowShotAimEvent(netWeapon, inputTick, aim));
    }

    private BowAimSample? ReadAim(EntityUid user)
    {
        var screen = _input.MouseScreenPosition;
        if (!screen.IsValid)
            return null;

        var cursor = _eye.PixelToMap(screen);
        var origin = _transform.GetMapCoordinates(user);
        var delta = cursor.Position - origin.Position;
        if (cursor.MapId != origin.MapId || delta.LengthSquared() is not (> 0.000001f and <= float.MaxValue))
            return null;

        return new BowAimSample(_timing.CurTick, delta.ToWorldAngle());
    }

    private void OnShotQueued(BowShotQueuedEvent args)
        => RecordServerAim(args.Bow, args.ShotInputTick, args.FireTick, args.Aim);

    private void OnBowState(Entity<MedievalBowChargeComponent> bow, ref AfterAutoHandleStateEvent args)
    {
        if (bow.Comp.ChargingUser == _player.LocalEntity && bow.Comp.QueuedShot is { } shot)
            RecordServerAim(GetNetEntity(bow), shot.InputTick, shot.FireTick, shot.Aim);
    }

    private void OnRangedWindupState(Entity<RangedAttackWindupComponent> user, ref AfterAutoHandleStateEvent args)
    {
        if (user.Owner == _player.LocalEntity && user.Comp.Pending is { } attack)
            RecordServerAim(GetNetEntity(user), attack.InputTick, attack.ReleaseTick, attack.Aim);
    }

    private void RecordServerAim(NetEntity bow, GameTick inputTick, GameTick fireTick, BowAimSample aim)
    {
        if (_serverShot is { } known && known.Bow == bow && known.ShotInputTick == inputTick &&
            known.Aim.InputTick > aim.InputTick)
            return;

        _serverShot = (bow, inputTick, fireTick, aim);
        TryCorrectAim();
    }

    private void OnPredictedLaunch(PredictedBowLaunchEvent args)
    {
        if (!_prediction.Contains(new ProjectilePredictionKey(args.Bow, args.ShotInputTick, 0)))
            return;

        _lastLaunch = (args.Bow, args.ShotInputTick);
        _predictedShot = args;
        TryCorrectAim();
    }

    private void ClearShot()
    {
        _wasPrimaryDown = false;
        _wasSecondaryDown = false;
        _serverShot = null;
        _predictedShot = null;
        _lastLaunch = null;
    }

    private void TryCorrectAim()
    {
        if (_serverShot is not { } server || _predictedShot is not { } predicted)
            return;
        if (server.Bow != predicted.Bow || server.ShotInputTick != predicted.ShotInputTick)
            return;
        var ticksEarly = (long) server.FireTick.Value - predicted.FireTick.Value;
        if (ticksEarly is < 1 or > AdvancedAttackSystem.MaxBowAimTickDifference)
            return;
        var sampleAge = (long) predicted.FireTick.Value - predicted.Aim.InputTick.Value;
        if (sampleAge is < 0 or > AdvancedAttackSystem.MaxBowAimTickDifference)
            return;

        var delta = Math.Abs(Angle.ShortestDistance(server.Aim.Direction, predicted.Aim.Direction).Degrees);
        if (delta is <= AdvancedAttackSystem.MinBowAimCorrectionDegrees or > AdvancedAttackSystem.MaxBowAimCorrectionDegrees)
            return;

        _predictedShot = null;
        RaiseNetworkEvent(new BowAimCorrectionEvent(
            predicted.Bow, predicted.ShotInputTick, predicted.FireTick, predicted.Aim.InputTick));
    }
}
