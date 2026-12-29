using Content.Client.Eui;
using Content.Shared.Eui;
using Content.Shared.Imperial.Medieval.SpeakWithDead;
using JetBrains.Annotations;
using Robust.Client.Graphics;

namespace Content.Client.Imperial.Medieval.SpeakWithDead;

[UsedImplicitly]
public sealed class SpeakWithDeadGhostEui : BaseEui
{
    private SpeakWithDeadGhostWindow? _window;
    private bool _closing;

    public override void HandleState(EuiStateBase state)
    {
        if (state is not SpeakWithDeadGhostState ghostState || _window != null)
            return;

        _window = new SpeakWithDeadGhostWindow(ghostState);

        _window.OnAnswer += text =>
        {
            _closing = true;
            SendMessage(new SpeakWithDeadAnswerMessage(text));
            _window?.Close();
        };

        _window.OnRefuse += () =>
        {
            _closing = true;
            SendMessage(new SpeakWithDeadRefuseMessage());
            _window?.Close();
        };

        _window.OnClose += () =>
        {
            if (_closing)
                return;

            _closing = true;
            SendMessage(new CloseEuiMessage());
        };

        IoCManager.Resolve<IClyde>().RequestWindowAttention();
        _window.OpenCentered();
    }

    public override void Closed()
    {
        _closing = true;
        _window?.Close();
        _window = null;
    }
}
