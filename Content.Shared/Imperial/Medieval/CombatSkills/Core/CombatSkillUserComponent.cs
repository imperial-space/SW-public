using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

/// <summary>Tracks hand preference, accessible actions and sequence activity for one player.</summary>
// Хранит сведения о ведущей руке, доступных действиях и активных сериях игрока.
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CombatSkillUserComponent : Component
{
    // Future preference UI can call CombatSkillSystem.SetLeftHanded on the server.
    // В будущем интерфейс настроек сможет вызывать CombatSkillSystem.SetLeftHanded на сервере.
    /// <summary>Prefer the left hand when resolving the player's skill slots.</summary>
    // При заполнении слотов навыков игрока отдавать предпочтение левой руке.
    [DataField, AutoNetworkedField] public bool LeftHanded;
    /// <summary>Player-owned action currently accessible in the primary slot.</summary>
    // Действие игрока, доступное сейчас в основном слоте.
    [AutoNetworkedField] public EntityUid? PrimaryAction;
    /// <summary>Player-owned action currently accessible in the secondary slot.</summary>
    // Действие игрока, доступное сейчас в дополнительном слоте.
    [AutoNetworkedField] public EntityUid? SecondaryAction;
    /// <summary>Number of open sequences tracked for this user.</summary>
    // Число незавершённых серий игрока.
    [AutoNetworkedField] public int ActiveSequences;

    // Server-owned action entities persist in the player's action container when locked.
    // Only the two accessible slots and the predicted sequence count need replication.
    // Заблокированные действия остаются в контейнере действий игрока на сервере. Клиенту достаточно передавать два
    // доступных слота и предсказываемое число серий.
    internal readonly Dictionary<EntProtoId, EntityUid> KnownActions = new();
    internal readonly HashSet<EntProtoId> HeldSkills = new();
}
