using Content.Shared.Imperial.Medieval.Archery;
using Robust.Client.Player;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.Archery;

public sealed class MedievalBowChargeVisualSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    private EntityUid? _readyBow;
    private TimeSpan _readyStart;

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        if (_player.LocalEntity is not { } local)
            return;

        var query = EntityQueryEnumerator<MedievalBowChargeComponent>();
        while (query.MoveNext(out var bow, out var charge))
        {
            if (!charge.IsCharging || charge.ChargingUser != local || charge.QueuedShot != null)
                continue;

            var elapsed = (_timing.CurTime - charge.ChargeStartTime).TotalSeconds;
            if (elapsed < charge.MaxChargeTime ||
                (_readyBow == bow && _readyStart == charge.ChargeStartTime))
                continue;

            _readyBow = bow;
            _readyStart = charge.ChargeStartTime;
            if (charge.FullChargeSound is { } sound)
                _audio.PlayGlobal(sound, Filter.Local(), true);
        }
    }
}
