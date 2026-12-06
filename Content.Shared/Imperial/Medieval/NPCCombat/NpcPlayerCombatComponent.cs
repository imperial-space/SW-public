using Content.Shared.Imperial.Medieval.Blocking;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.NPCCombat;

/// <summary>Intrinsic combat settings enabled for the duration of player control.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class NpcPlayerCombatComponent : Component
{
    public const float HeavyStaminaCostMultiplier = 4f;
    public const float CombatStaminaRefund = 0.5f;

    [AutoNetworkedField] public float AttackStaminaCost;
    [AutoNetworkedField] public ProtoId<MedievalBlockProfilePrototype>? FallbackBlockProfile;
    [AutoNetworkedField] public bool CanParryIntrinsically;
    [AutoNetworkedField] public NpcHeavyStrike? HeavyStrike;

    public float HeavyAttackStaminaCost => AttackStaminaCost * HeavyStaminaCostMultiplier;

    // Track components created for possession so pre-existing configuration is retained.
    public bool GrantedStamina;
    public bool MeleeConfigured;
    public bool GrantedCombatStamina;
    public bool GrantedParry;
    public bool GrantedParryAbility;
    public bool GrantedParryStorage;
}
