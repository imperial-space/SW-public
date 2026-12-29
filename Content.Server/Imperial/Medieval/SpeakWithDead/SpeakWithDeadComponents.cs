using Content.Shared.Imperial.Medieval.Factions.Prototypes;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.SpeakWithDead;

/// <summary>
/// Метка амулета, дающего действие «Разговор с мёртвыми».
/// </summary>
[RegisterComponent]
public sealed partial class SpeakWithDeadAmuletComponent : Component
{
}

/// <summary>
/// Хранит прижизненную «память» трупа, по которой отвечает заклинание.
/// Снимок памяти заполняется в момент смерти персонажа.
/// </summary>
[RegisterComponent]
public sealed partial class SpeakWithDeadComponent : Component
{
    public string DeadName = string.Empty;
    public int? Age;
    public string Gender = "male";
    public string? Religion;
    public string? JobName;
    public string? FactionName;
    public ProtoId<MedievalFactionPrototype> Faction = string.Empty;
    public string? LastWords;
    public string? LanguageName;
    public string Language = "Universal";

    /// <summary>
    /// Игрок, которому принадлежало тело (чтобы найти его призрака).
    /// </summary>
    public NetUserId? PlayerUserId;

    /// <summary>
    /// Идентификатор души (OriginalOwnedEntity её разума) на момент смерти.
    /// Нужен, чтобы отличить именно этого призрака от чужого или от новой роли игрока.
    /// </summary>
    public NetEntity? MindOriginalEntity;

    /// <summary>
    /// Последний, кто нанёс персонажу урон. Используется, чтобы определить убийцу при смерти.
    /// </summary>
    public EntityUid? LastDamager;
    public NetUserId? LastDamagerUserId;
    public string? LastDamagerName;
    public List<string> LastDamageTypes = new();
    public string? LastWeaponName;

    /// <summary>
    /// Последние реплики персонажа при жизни — для вопросов «что ты знаешь о X».
    /// </summary>
    public List<string> LifeLog = new();

    public string? KillerName;
    public string? FalseKillerName;
    public NetUserId? KillerUserId;
    public EntityUid? KillerEntity;
    public bool Suicide;

    public int? DeathDay;
    public string? LastSpokenPartnerName;
    public List<string> CarriedItems = new();
    public List<string> PendingHandItems = new();
    public List<string> NearbyPeople = new();

    /// <summary>
    /// Имена существ, убитых этим персонажем за жизнь (до 10 последних).
    /// </summary>
    public List<string> KilledNames = new();

    /// <summary>
    /// Админский тестовый режим: оракул отвечает сразу, без призрака и без лимита вопросов.
    /// </summary>
    public bool TestAnswerMode;
}

/// <summary>
/// Один кастомный факт, который труп сообщает на вопрос с подходящим ключевым словом.
/// </summary>
[DataDefinition]
public sealed partial class SpeakWithDeadFact
{
    [DataField(required: true)]
    public List<string> Keywords = new();

    /// <summary>
    /// Текст ответа (может быть ключом локализации).
    /// </summary>
    [DataField(required: true)]
    public string Answer = string.Empty;

    /// <summary>
    /// Раскрывать ли факт враждебно настроенному спрашивающему.
    /// </summary>
    [DataField]
    public bool RevealToEnemies;
}

/// <summary>
/// Дополнительные факты трупа для квестовых и сюжетных персонажей.
/// Проверяются раньше стандартных ответов оракула и оракульного ИИ.
/// </summary>
[RegisterComponent]
public sealed partial class SpeakWithDeadKnowledgeComponent : Component
{
    [DataField]
    public List<SpeakWithDeadFact> Facts = new();
}
