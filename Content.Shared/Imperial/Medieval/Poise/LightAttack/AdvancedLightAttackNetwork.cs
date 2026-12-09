using Content.Shared.Imperial.Medieval.Blocking;
using Robust.Shared.Network;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

/// <summary>
/// Application-lifetime registration for direct melee cues.
/// NetManager outlives client entity systems across disconnect/reconnect, so its
/// callback must not belong to a particular world's AdvancedAttackSystem.
/// </summary>
public sealed class AdvancedLightAttackNetwork
{
    [Dependency] private readonly INetManager _net = default!;
    private bool _initialized;

    public event Action<MsgAdvancedLightAttackCue>? CueReceived;
    public event Action<MsgMedievalBlockCue>? BlockCueReceived;

    public void Initialize()
    {
        if (_initialized)
            return;

        _net.RegisterNetMessage<MsgAdvancedLightAttackCue>(OnCue, NetMessageAccept.Client);
        _net.RegisterNetMessage<MsgMedievalBlockCue>(OnBlockCue, NetMessageAccept.Client);
        _initialized = true;
    }

    private void OnCue(MsgAdvancedLightAttackCue message)
        => CueReceived?.Invoke(message);

    private void OnBlockCue(MsgMedievalBlockCue message)
        => BlockCueReceived?.Invoke(message);
}
