using Content.Shared.Imperial.Medieval.Cooking;
using Robust.Shared.Map;

namespace Content.Server.Imperial.Medieval.Cooking;

// keeps where each player aims on a stove, empty hand clicks have no position
public sealed class MedievalStoveAimSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<MedievalStoveAimEvent>(OnAim);
    }

    // stove and point come from the client, they only pick between allowed actions
    private void OnAim(MedievalStoveAimEvent msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user
            || !TryGetEntity(msg.Stove, out var stove)
            || !HasComp<MedievalOvenComponent>(stove))
            return;

        var point = GetCoordinates(msg.Point);
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)
            || _transform.GetMapId(point) != Transform(stove.Value).MapID)
            return;

        var aim = EnsureComp<MedievalStoveAimComponent>(user);
        aim.Stove = stove;
        aim.Point = point;
    }

    // false when the client never said where it aims, callers keep the old rules
    public bool TryGetAim(EntityUid user, EntityUid stove, out EntityCoordinates point)
    {
        point = default;
        if (!TryComp<MedievalStoveAimComponent>(user, out var aim) || aim.Stove != stove)
            return false;

        point = aim.Point;
        return true;
    }
}
