using Content.Shared.Imperial.Medieval.Wielding;
using Content.Shared.Wieldable.Components;
using Robust.Client.Graphics;
using Robust.Shared.GameStates;

namespace Content.Client.Items.Systems;

public sealed partial class ItemSystem
{
    private void InitializeMedievalGripVisuals()
    {
        SubscribeLocalEvent<WieldableComponent, AfterAutoHandleStateEvent>(OnWieldableState);
        SubscribeLocalEvent<MedievalMeleeGripComponent, ComponentStartup>(OnMedievalGripStartup);
    }

    private void OnWieldableState(EntityUid uid, WieldableComponent component, ref AfterAutoHandleStateEvent args)
    {
        if (HasComp<MedievalMeleeGripComponent>(uid))
            VisualsChanged(uid);
    }

    private void OnMedievalGripStartup(EntityUid uid, MedievalMeleeGripComponent component, ComponentStartup args)
        => VisualsChanged(uid);

    private string GetMedievalGripState(EntityUid uid, RSI rsi, string handState, string normalState)
    {
        if (!HasComp<MedievalMeleeGripComponent>(uid) ||
            !TryComp<WieldableComponent>(uid, out var wieldable) ||
            wieldable is not { Wielded: true, WieldedInhandPrefix: { } prefix })
            return normalState;

        var wieldedState = $"{prefix}-{handState}";
        return rsi.TryGetState(wieldedState, out _) ? wieldedState : normalState;
    }
}
