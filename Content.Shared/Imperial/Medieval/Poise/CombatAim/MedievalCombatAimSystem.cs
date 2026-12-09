using System.Numerics;
using Content.Shared.CombatMode;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Interaction;
using Content.Shared.MeleeParry.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.NPC;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Poise.CombatAim;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class MedievalCombatAimComponent : Component
{
    public override bool SendOnlyToOwner => true;

    [AutoNetworkedField] public Angle? CursorGoal;
}

[Serializable, NetSerializable]
public sealed class MedievalCombatAimEvent(Angle direction) : EntityEventArgs
{
    public readonly Angle Direction = direction;
}

/// <summary>Applies the turn budget once per tick for every committed attack and guard.</summary>
public sealed class MedievalCombatAimSystem : EntitySystem
{
    public const int GuardStep = 45;
    public const int GuardSectorCount = 360 / GuardStep;
    private const double BaseTurnSpeed = 720;

    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly MedievalBlockingSystem _blocking = default!;
    [Dependency] private readonly SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly RotateToFaceSystem _rotate = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesBefore.Add(typeof(AdvancedAttackSystem));
        SubscribeAllEvent<MedievalCombatAimEvent>(OnAim);
        SubscribeLocalEvent<NpcMeleeWindupComponent, RefreshMovementSpeedModifiersEvent>(OnNpcWindupSpeed);
    }

    /// <summary>Returns the continuous world-facing angle after the combat turn limit is applied.</summary>
    public Angle GetGuardHeading(TransformComponent transform, Angle worldFacing) => worldFacing;

    public static int GuardCoverage(float degrees)
    {
        return float.IsFinite(degrees)
                ? GuardStep * (int)MathF.Round(Math.Clamp(degrees, 0f, 360f) / GuardStep, MidpointRounding.AwayFromZero)
                : 0;
    }


    public static int AttackDisplayWidth(float degrees)
    {
        return degrees <= 120 ? 120 : degrees <= 240 ? 240 : 360;
    }


    internal void StartGuardAim(EntityUid user)
    {
        if (!ControlsFacing(user))
        {
            var aim = EnsureComp<MedievalCombatAimComponent>(user);
            aim.CursorGoal = null;
            Dirty(user, aim);
        }
    }

    internal void SetGoal(EntityUid user, MapCoordinates coordinates)
    {
        var delta = coordinates.Position - _transform.GetWorldPosition(user);
        if (delta.LengthSquared() > 0.000001f)
            SetGoal(user, delta.ToWorldAngle());
        else
            EnsureComp<MedievalCombatAimComponent>(user);
    }

    public void AimNpcGuard(EntityUid user, MapCoordinates target)
    {
        if (_net.IsServer && HasComp<ActiveNPCComponent>(user) && Transform(user).MapID == target.MapId)
            SetGoal(user, target);
    }

    private void SetGoal(EntityUid user, Angle goal)
    {
        var aim = EnsureComp<MedievalCombatAimComponent>(user);
        if (aim.CursorGoal == goal)
            return;
        aim.CursorGoal = goal;
        Dirty(user, aim);
    }

    private void OnAim(MedievalCombatAimEvent args, EntitySessionEventArgs session)
    {
        if (session.SenderSession.AttachedEntity is not { } user || !ControlsFacing(user) ||
            !double.IsFinite(args.Direction.Theta) || Math.Abs(args.Direction.Theta) > Math.Tau)
            return;
        SetGoal(user, args.Direction);
    }

    public bool ControlsFacing(EntityUid user)
    {
        return (HasComp<AdvancedLightAttackUserComponent>(user) || HasComp<MedievalBlockStateComponent>(user)) &&
               GetTurnMultiplier(user) != null;
    }


    private double? GetTurnSpeed(EntityUid user) => GetTurnMultiplier(user) * BaseTurnSpeed;

    private double? GetTurnMultiplier(EntityUid user)
    {
        if (!_combat.IsInCombatMode(user))
            return null;

        double? multiplier = null;
        var npcWindup = UsesNpcWindupRules(user) && TryComp<NpcMeleeWindupComponent>(user, out var settings)
            ? settings
            : null;
        var npcTurn = npcWindup == null ? (double?) null :
            SanitizeMultiplier(_prototypes.Index(npcWindup.TurningPreset).MaxTurnSpeed / (float) BaseTurnSpeed);
        var now = _timing.CurTime;
        if (_blocking.GetGuard(user, now) is { } guard)
            multiplier = (npcTurn ?? 1d) * SanitizeMultiplier(guard.Profile.TurningMultiplier);
        if (npcTurn is { } parryTurn && TryComp<NpcDefenseComponent>(user, out var defense) && defense.ParryChance != null &&
            TryComp<MeleeParryStorageComponent>(user, out var parry) && parry.VisualStarts <= now && now < parry.VisualEnds)
            multiplier = Math.Min(multiplier ?? parryTurn, parryTurn);
        EntityUid? selected = null;
        if (_melee.TryGetWeapon(user, out var weapon, out _))
        {
            selected = weapon;
            IncludeAttack(weapon);
        }

        foreach (var held in _hands.EnumerateHeld(user))
        {
            if (held != selected)
                IncludeAttack(held);
        }

        return multiplier;

        void IncludeAttack(EntityUid candidate)
        {
            if (!TryComp<AdvancedLightAttackComponent>(candidate, out var attack) ||
                attack.Attacker != user || attack.Phase != AdvancedLightAttackPhase.Windup)
                return;
            var limit = npcTurn ?? SanitizeMultiplier(_blocking.GetProfile(candidate)?.TurningMultiplier ?? 1f);
            multiplier = Math.Min(multiplier ?? limit, limit);
        }
    }

    private static double SanitizeMultiplier(float value)
    {
        return float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1;
    }

    internal void RefreshNpcWindupSpeed(EntityUid user)
    {
        if ((_net.IsServer || _players.LocalEntity == user) && HasComp<NpcMeleeWindupComponent>(user) && !TerminatingOrDeleted(user))
            _movement.RefreshMovementSpeedModifiers(user);
    }

    private bool UsesNpcWindupRules(EntityUid user) =>
        HasComp<ActiveNPCComponent>(user) || HasComp<NpcPlayerCombatComponent>(user);

    private void OnNpcWindupSpeed(EntityUid user, NpcMeleeWindupComponent component, RefreshMovementSpeedModifiersEvent args)
    {
        if ((!_net.IsServer && _players.LocalEntity != user) || !UsesNpcWindupRules(user))
            return;
        if (!_melee.TryGetWeapon(user, out var weapon, out _) || !TryComp<AdvancedLightAttackComponent>(weapon, out var attack))
            return;
        if (attack.Attacker != user || attack.Phase != AdvancedLightAttackPhase.Windup)
            return;

        var preset = _prototypes.Index(component.MovementPreset);
        var heavy = attack.IsCharged || attack.NpcHeavyStrike != null;
        var speed = (float)SanitizeMultiplier(1f - (heavy ? preset.HeavyPenalty : preset.NormalPenalty));
        // The blocking system applies its multiplier to the same event. Only add the difference.
        var guardSpeed = _blocking.GetGuard(user, _timing.CurTime) is { } guard
            ? (float)SanitizeMultiplier(guard.Profile.MovementMultiplier)
            : 1f;
        if (speed < guardSpeed)
            args.ModifySpeed(speed / guardSpeed);
    }


    internal EntityCoordinates GetStrikeCoordinates(EntityUid user, float range, NetCoordinates cursor)
    {
        var xform = Transform(user);
        var (center, direction) = _transform.GetWorldPositionRotation(xform);
        var distance = 0f;
        if (TryGetEntity(cursor.NetEntity, out var coordinateEntity))
        {
            var coordinates = new EntityCoordinates(coordinateEntity.Value, cursor.Position);
            if (coordinates.IsValid(EntityManager))
            {
                var target = _transform.ToMapCoordinates(coordinates);
                if (target.MapId == xform.MapID)
                    distance = MathF.Min(range, Vector2.Distance(center, target.Position));
            }
        }

        if (distance <= 0.0001f && HasComp<NpcMeleeWindupComponent>(user) && UsesNpcWindupRules(user))
            distance = range;

        var aim = new MapCoordinates(center + direction.ToWorldVec() * distance, xform.MapID);
        return xform.GridUid is { } grid ? _transform.ToCoordinates(grid, aim) : _transform.ToCoordinates(aim);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<MedievalCombatAimComponent, TransformComponent>();
        while (query.MoveNext(out var user, out var aim, out var transform))
        {
            if (_net.IsClient && _players.LocalEntity != user)
                continue;

            if (aim.CursorGoal is not { } desired || GetTurnSpeed(user) is not { } speed)
                continue;

            var current = _transform.GetWorldRotation(transform);
            var difference = Angle.ShortestDistance(current, desired).Theta;
            var step = Angle.FromDegrees(speed * frameTime).Theta;
            if (difference != 0)
                _rotate.ApplyFacingAngle(user, current + Math.Clamp(difference, -step, step), transform);
        }
    }
}
