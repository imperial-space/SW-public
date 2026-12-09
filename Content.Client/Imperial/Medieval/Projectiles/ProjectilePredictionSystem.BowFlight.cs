using System.Numerics;
using Content.Shared.Projectiles;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;

namespace Content.Client.Projectiles;

public sealed partial class ProjectilePredictionSystem
{
    private readonly Dictionary<EntityUid, BowFlightBlend> _bowFlightBlends = new();

    private readonly record struct BowFlightBlend(
        Vector2 SpriteOffset, Vector2 WorldOffset, MapId Map, TimeSpan Started, double Seconds);

    private bool TryBlendBowFlight(ProjectilePredictionKey key, EntityUid local, EntityUid server,
        TransformComponent serverTransform)
    {
        if (_confirmed.ContainsKey(key) || !_flight.TryGetValue(local, out var flight) ||
            !TryComp<SpriteComponent>(server, out var sprite))
            return false;

        if (!TryComp<PhysicsComponent>(local, out var localBody) ||
            !TryComp<PhysicsComponent>(server, out var serverBody))
            return false;

        // Compare headings so the age of the server snapshot alone cannot trigger a handoff.
        var localVelocity = _physics.GetMapLinearVelocity(local, localBody);
        var serverVelocity = _physics.GetMapLinearVelocity(server, serverBody);
        var speed = serverVelocity.Length();
        if (speed <= 0.01f || localVelocity.LengthSquared() <= 0.0001f)
            return false;

        var headingDelta = Math.Abs(Angle.ShortestDistance(localVelocity.ToWorldAngle(), serverVelocity.ToWorldAngle()).Degrees);
        if (headingDelta < 0.25)
            return false;

        var position = _transform.GetMapCoordinates(serverTransform);
        if (position.MapId != flight.Drawn.MapId)
            return false;

        var offset = flight.Drawn.Position - position.Position;
        var forwardOffset = Math.Max(0f, Vector2.Dot(offset, serverVelocity / speed));
        // Leave enough time to ease out the lead without visibly reversing the arrow.
        var seconds = Math.Max(0.08, 2 * forwardOffset / speed);
        if (seconds > 0.20 || offset.LengthSquared() > 4f)
            return false;

        _bowFlightBlends[server] = new BowFlightBlend(sprite.Offset, offset, position.MapId, _timing.RealTime, seconds);
        var eyeRotation = _eye.CurrentEye?.Rotation ?? Angle.Zero;
        var rotation = _transform.GetWorldRotation(serverTransform);
        _sprites.SetOffset((server, sprite), sprite.Offset + WorldToSpriteOffset(sprite, rotation, offset, eyeRotation));
        Retire(key);
        return true;
    }

    private void UpdateBowFlightBlends(Angle eyeRotation)
    {
        if (_bowFlightBlends.Count == 0)
            return;

        using var blends = Snapshot(_bowFlightBlends);
        foreach (var (uid, blend) in blends)
        {
            var progress = (float) ((_timing.RealTime - blend.Started).TotalSeconds / blend.Seconds);
            if (progress >= 1f || CompOrNull<ProjectileComponent>(uid) is not { ProjectileSpent: false } ||
                CompOrNull<EmbeddableProjectileComponent>(uid)?.EmbeddedIntoUid != null)
            {
                EndBowFlightBlend(uid);
                continue;
            }

            var xform = Transform(uid);
            if (xform.MapID != blend.Map)
            {
                EndBowFlightBlend(uid);
                continue;
            }

            if (!TryComp<SpriteComponent>(uid, out var sprite))
            {
                _bowFlightBlends.Remove(uid);
                continue;
            }

            progress = Math.Clamp(progress, 0f, 1f);
            var remaining = 1f - progress * progress * (3f - 2f * progress);
            var rotation = _transform.GetWorldRotation(xform);
            var offset = WorldToSpriteOffset(sprite, rotation, blend.WorldOffset * remaining, eyeRotation);
            _sprites.SetOffset((uid, sprite), blend.SpriteOffset + offset);
        }
    }

    private void EndBowFlightBlend(EntityUid uid)
    {
        if (_bowFlightBlends.Remove(uid, out var blend) && TryComp<SpriteComponent>(uid, out var sprite))
            _sprites.SetOffset((uid, sprite), blend.SpriteOffset);
    }
}
