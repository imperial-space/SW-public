using Content.Server.EUI;
using Content.Shared.Eui;
using Content.Shared.Imperial.Medieval.SpeakWithDead;

namespace Content.Server.Imperial.Medieval.SpeakWithDead;

public sealed class SpeakWithDeadGhostEui : BaseEui
{
    private readonly SpeakWithDeadSystem _system;
    private readonly EntityUid _corpse;
    private readonly SpeakWithDeadGhostState _state;

    public SpeakWithDeadGhostEui(SpeakWithDeadSystem system, EntityUid corpse, SpeakWithDeadGhostState state)
    {
        _system = system;
        _corpse = corpse;
        _state = state;
    }

    public override void Opened()
    {
        StateDirty();
    }

    public override EuiStateBase GetNewState()
    {
        return _state;
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);

        if (msg is SpeakWithDeadAnswerMessage answer)
            _system.OnGhostAnswer(_corpse, this, answer.Text);
        else if (msg is SpeakWithDeadRefuseMessage)
            _system.OnGhostRefuse(_corpse, this);
    }

    public override void Closed()
    {
        _system.OnGhostEuiClosed(_corpse, this);
    }
}
