using Content.Shared.Imperial.Medieval.Poise.CombatAim;

namespace Content.Server.Imperial.Medieval.Poise.CombatAim;

public sealed class MeleeIndicatorArtworkSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<SetMeleeIndicatorArtworkEvent>(OnSetArtwork);
    }

    private void OnSetArtwork(SetMeleeIndicatorArtworkEvent message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } character ||
            TerminatingOrDeleted(character) || GetNetEntity(character) != message.Character)
            return;

        if (!TryComp<MeleeIndicatorStyleComponent>(character, out var style))
        {
            if (!message.UseCharacterArtwork)
                return;

            style = AddComp<MeleeIndicatorStyleComponent>(character);
        }

        if (style.UseCharacterArtwork == message.UseCharacterArtwork)
            return;

        style.UseCharacterArtwork = message.UseCharacterArtwork;
        Dirty(character, style);
    }
}
