using Content.Server.Chat.Systems;
using Content.Shared.Chat;
using Content.Shared.Imperial.Medieval.Plague;
using Robust.Shared.Console;
using Robust.Shared.Enums;

namespace Content.Server.Imperial.Medieval.Plague;

public sealed partial class MedievalPlagueSystem
{
    [Dependency]
    private readonly IConsoleHost _console = default!;
    [Dependency]
    private readonly ChatSystem _speech = default!;

    private void InitializeSpeech()
        => _console.AnyCommandExecuted += OnSpeechCommand;

    public override void Shutdown()
    {
        _console.AnyCommandExecuted -= OnSpeechCommand;
        base.Shutdown();
    }

    private bool IsSpeechBlocked(EntityUid uid, PlagueBlockSpeechComponent comp)
        => TryComp<MedievalPlaguePatientComponent>(uid, out var patient) && !_mobState.IsDead(uid) &&
            !_mobState.IsCritical(uid) && patient.Elapsed < comp.BlockUntil;

    private void OnSpeechCommand(IConsoleShell shell, string command, string argStr, string[] args)
    {
        if (command is not ("say" or "whisper") || args.Length == 0 ||
            shell.Player is not { Status: SessionStatus.InGame, AttachedEntity: { } uid } session ||
            !TryComp<PlagueBlockSpeechComponent>(uid, out var speech) || !IsSpeechBlocked(uid, speech) ||
            _speech.CheckIgnoreSpeechBlocker(uid, false))
            return;

        var text = string.Join(" ", args).Trim();
        if (string.IsNullOrEmpty(text))
            return;

        var channel = command == "whisper" ? ChatSelectChannel.Whisper : ChatSelectChannel.Local;
        RaiseNetworkEvent(new PlagueSpeechBlockedMessage(Guid.NewGuid(), GetNetEntity(uid), text, channel), session);
    }
}
