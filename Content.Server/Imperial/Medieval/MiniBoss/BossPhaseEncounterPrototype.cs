using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Описание фазового босса: список мобов-фаз, прототип арены и правила завершения боя.
/// </summary>
[Prototype("bossPhaseEncounter")]
public sealed partial class BossPhaseEncounterPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    /// Прототипы мобов, которые спавнятся по очереди. Первый — первая фаза, последний — финальная.
    /// </summary>
    [DataField(required: true)]
    public List<EntProtoId> Phases = new();

    /// <summary>
    /// Прототип сущности арены. Создаётся при активации предмета и удаляется по окончании боя.
    /// </summary>
    [DataField]
    public EntProtoId? ArenaPrototype;

    /// <summary>
    /// Необязательный визуальный эффект, который спавнится в центре арены при активации предмета.
    /// </summary>
    [DataField]
    public EntProtoId? StartEffectPrototype;

    /// <summary>
    /// Задержка перед спавном первой фазы (в секундах).
    /// </summary>
    [DataField]
    public float StartDelay = 6f;

    /// <summary>
    /// Задержка между смертью одной фазы и спавном следующей (в секундах).
    /// </summary>
    [DataField]
    public float PhaseDelay;

    /// <summary>
    /// Задержка перед сбросом боя после гибели всех участников (в секундах).
    /// </summary>
    [DataField]
    public float WipeDelay = 3f;

    /// <summary>
    /// Радиус поиска свободной клетки для центра арены вокруг места использования предмета.
    /// </summary>
    [DataField]
    public float CenterSearchRadius = 35f;

    /// <summary>
    /// Радиус, в котором игроки считаются участниками боя.
    /// </summary>
    [DataField]
    public float ParticipantRadius = 20f;

    /// <summary>
    /// Возвращать ли предмет-спавнер в исходную точку при проигрыше игроков.
    /// </summary>
    [DataField]
    public bool ReturnItemOnWipe = true;

    /// <summary>
    /// Удалять ли живого босса при проигрыше игроков.
    /// </summary>
    [DataField]
    public bool DeleteBossOnWipe = true;

    /// <summary>
    /// Необязательный прототип предмета для возврата. По умолчанию возвращается активированный предмет.
    /// </summary>
    [DataField]
    public EntProtoId? ReturnItemPrototype;

    /// <summary>
    /// Необязательный трек, который играет на протяжении всего боя.
    /// Пример:
    /// music:
    ///   path: /Audio/Imperial/Medieval/MyMusic/boss.ogg
    ///   params:
    ///     volume: -6
    /// </summary>
    [DataField]
    public SoundSpecifier? Music;

    /// <summary>
    /// Number of alive participants up to which phase health stays at its base value.
    /// </summary>
    [DataField]
    public int HealthScalingMinPlayers = 2;

    /// <summary>
    /// Number of alive participants at which phase health reaches <see cref="HealthScalingMaxMultiplier"/>.
    /// </summary>
    [DataField]
    public int HealthScalingMaxPlayers = 8;

    /// <summary>
    /// Maximum health multiplier applied when <see cref="HealthScalingMaxPlayers"/> or more players are present.
    /// </summary>
    [DataField]
    public float HealthScalingMaxMultiplier = 2.5f;
}
