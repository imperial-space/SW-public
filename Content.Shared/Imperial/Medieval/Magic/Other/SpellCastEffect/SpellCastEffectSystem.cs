using System.Numerics;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Popups;
using Robust.Shared.Network;

namespace Content.Shared.Imperial.Medieval.Magic.SpellCastEffect;

public sealed partial class EffectSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly INetManager _net = default!;

    [Dependency] private readonly SharedHandsSystem _handsSystem = default!;
    [Dependency] private readonly SharedPopupSystem _popupSystem = default!;
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SpellCastEffectComponent, MedievalBeforeCastSpellEvent>(OnBeforeCast);
        SubscribeLocalEvent<SpellCastEffectComponent, MedievalAfterCastSpellEvent>(OnAfterCast);
        SubscribeLocalEvent<SpellCastEffectComponent, MedievalFailCastSpellEvent>(OnFailCast);
    }

    private void OnBeforeCast(EntityUid uid, SpellCastEffectComponent component, ref MedievalBeforeCastSpellEvent args)
    {
        if (_handsSystem.TryGetEmptyHand(args.Performer, out _) == false)
        {
            _popupSystem.PopupClient(Loc.GetString("medieval-magic-free-hand-required"), args.Performer);
            return;
        }


        // state lives on the action, so other casters are not affected
        if (component.EffectProto != "" && !EffectActive(component) && _net.IsServer)
        {
            var effect = Spawn(component.EffectProto, Transform(args.Performer).Coordinates);
            _transform.SetParent(effect, args.Performer);
            component.Effect = effect;

            if (component.ForwardEffectProto is { } forwardProto)
            {
                var forward = Spawn(forwardProto, Transform(args.Performer).Coordinates);
                _transform.SetParent(forward, args.Performer);
                _transform.SetLocalPosition(forward, new Vector2(0f, -component.ForwardEffectOffset));
                component.ForwardEffect = forward;
            }
        }
    }

    private void OnAfterCast(EntityUid uid, SpellCastEffectComponent component, ref MedievalAfterCastSpellEvent args)
    {
        component.Effect = null;
        RemoveForwardEffect(component);
    }

    private void OnFailCast(EntityUid uid, SpellCastEffectComponent component, MedievalFailCastSpellEvent args)
    {
        component.Effect = null;
        RemoveForwardEffect(component);
    }

    // the main effect despawns by itself, so a lost cast cannot block it forever
    private bool EffectActive(SpellCastEffectComponent component)
    {
        return component.Effect is { } effect && !TerminatingOrDeleted(effect);
    }

    private void RemoveForwardEffect(SpellCastEffectComponent component)
    {
        if (component.ForwardEffect is not { } effect)
            return;

        component.ForwardEffect = null;

        if (_net.IsServer && !TerminatingOrDeleted(effect))
            QueueDel(effect);
    }
}
