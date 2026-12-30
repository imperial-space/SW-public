using System.Linq;
using System.Numerics;
using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.MobDash;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Stunnable; // <--- Для SharedStunSystem
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.MobDash;

public sealed class MobDashActionSystem : EntitySystem
{
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!; // <--- ДОБАВЛЕНО

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MobDashActionEvent>(OnDashAction);
    }

    private void OnDashAction(MobDashActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        var performer = args.Performer;
        if (!TryComp<PhysicsComponent>(performer, out var physics))
            return;

        var targetMapCoords = _transform.ToMapCoordinates(args.Target);
        var targetVector = targetMapCoords.Position;
        var originPos = _transform.GetWorldPosition(performer);
        
        var direction = targetVector - originPos;
        if (direction.LengthSquared() < 0.01f)
            return;

        direction = Vector2.Normalize(direction);

        var dashing = EnsureComp<MobDashingComponent>(performer);
        dashing.Direction = direction;
        dashing.Speed = args.DashSpeed;
        dashing.EndTime = _timing.CurTime + TimeSpan.FromSeconds(args.DashDuration);
        dashing.HitRadius = args.HitRadius;
        dashing.Damage = args.DashDamage;
        dashing.NextDamageTick = _timing.CurTime;
        
        dashing.DashSound = args.DashSound;
        dashing.SoundPlayed = false;

        _physics.SetLinearVelocity(performer, direction * args.DashSpeed, body: physics);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MobDashingComponent>();

        while (query.MoveNext(out var uid, out var dashing))
        {
            if (now >= dashing.EndTime || Deleted(uid))
            {
                if (TryComp<PhysicsComponent>(uid, out var physics))
                    _physics.SetLinearVelocity(uid, Vector2.Zero, body: physics);
                RemComp<MobDashingComponent>(uid);
                continue;
            }

            if (!dashing.SoundPlayed && dashing.DashSound != null)
            {
                _audio.PlayPvs(dashing.DashSound, uid);
                dashing.SoundPlayed = true;
            }

            var currentPos = _transform.GetWorldPosition(uid);
            var newPos = currentPos + dashing.Direction * dashing.Speed * frameTime;
            
            if (IsPathBlocked(uid, currentPos, newPos))
            {
                dashing.EndTime = TimeSpan.Zero;
                continue;
            }

            _transform.SetWorldPosition(uid, newPos);

            if (now >= dashing.NextDamageTick)
            {
                dashing.NextDamageTick = now + TimeSpan.FromSeconds(0.1);
                var entities = _lookup.GetEntitiesInRange(uid, dashing.HitRadius);
                foreach (var hit in entities)
                {
                    if (hit == uid) continue;
                    if (!HasComp<DamageableComponent>(hit)) continue;
                    if (!_mobState.IsAlive(hit)) continue;

                    _damageable.TryChangeDamage(hit, dashing.Damage, origin: uid);
                    
                    // <--- ДОБАВЛЕНО: Сбиваем с ног при попадании
                    if (TryComp<KnockedDownComponent>(hit, out _))
                        continue; // Уже лежит, не сбиваем повторно
                        
                    _stun.TryKnockdown(hit, TimeSpan.FromSeconds(2), true);
                }
            }
        }
    }

    private bool IsPathBlocked(EntityUid uid, Vector2 from, Vector2 to)
    {
        var direction = to - from;
        var distance = direction.Length();
        if (distance < 0.01f) return false;

        var ray = new CollisionRay(from, Vector2.Normalize(direction), (int) CollisionGroup.MobMask);
        var results = _physics.IntersectRay(Transform(uid).MapID, ray, distance, uid, false);
        
        return results.Any();
    }
}