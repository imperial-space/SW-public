using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Poise.CombatAim;

/// <summary>Artwork supplied by a weapon, shield, or character for the unified melee indicator.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true)]
public sealed partial class MeleeIndicatorStyleComponent : Component
{
    [DataField, AutoNetworkedField]
    public ProtoId<MeleeIndicatorStylePrototype>? Style;

    /// <summary>Optional separate artwork for charged attack sweeps.</summary>
    [DataField, AutoNetworkedField]
    public ProtoId<MeleeIndicatorStylePrototype>? ChargedStyle;

    /// <summary>Whether observers should source this character's indicator art from the character.</summary>
    [DataField, AutoNetworkedField]
    public bool UseCharacterArtwork;
}

/// <summary>An optional set of replacement textures for the unified melee indicator.</summary>
[Prototype("meleeIndicatorStyle")]
public sealed partial class MeleeIndicatorStylePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>The RSI containing this style's melee indicator states, relative to Textures.</summary>
    [DataField]
    public ResPath? Sprite;

    /// <summary>Legacy loose-texture directory for styles created before the RSI migration.</summary>
    [DataField]
    public ResPath? SpriteDirectory;
}

[Serializable, NetSerializable]
public sealed class SetMeleeIndicatorArtworkEvent(NetEntity character, bool useCharacterArtwork) : EntityEventArgs
{
    public readonly NetEntity Character = character;
    public readonly bool UseCharacterArtwork = useCharacterArtwork;
}
