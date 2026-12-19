namespace Content.Server.NPC.Components;

public sealed partial class NPCMeleeCombatComponent
{
    // Keep the original target through the committed windup.
    internal (EntityUid Weapon, uint AttackId, EntityUid Target)? PendingLightAttack;
}
