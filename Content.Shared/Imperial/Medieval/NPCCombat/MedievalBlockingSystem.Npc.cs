using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.MeleeParry.Components;
using Content.Shared.NPC;
using Content.Shared.Weapons.Melee;
using Content.Shared.Imperial.Medieval.Poise.CombatAim;

namespace Content.Shared.Imperial.Medieval.Blocking;

public sealed partial class MedievalBlockingSystem
{
    public bool TryStartNpcBlock(EntityUid user)
    {
        var now = _timing.CurTime;
        if (!_net.IsServer || !HasComp<ActiveNPCComponent>(user) || !HasComp<NpcDefenseComponent>(user))
            return false;
        if (!CanGuard(user) || CompOrNull<MeleeParryStorageComponent>(user)?.VisualEnds > now)
            return false;

        if (FindActiveItem(user, out var weaponSource) is not { } item)
            return false;
        var profile = (weaponSource ?? ResolveActiveBlock(user, item))?.CreateProfile();
        if (profile == null)
            return false;

        var state = EnsureComp<MedievalBlockStateComponent>(user);
        if (now < state.NextActiveBlockTime || !CanStartActiveBlock(user, state, now) || _advancedAttack.HasPendingMeleeAttack(user))
            return false;

        var window = TimeSpan.FromSeconds(profile.Window);
        var reuse = window + TimeSpan.FromSeconds(Math.Max(0f, profile.Cooldown));
        BeginActiveBlock(user, item, state, profile, now, window, reuse);
        return true;
    }

    public EntityUid? GetNpcStanceShield(EntityUid user, NpcDefenseComponent? npc = null)
    {
        if (!Resolve(user, ref npc, false) || npc.StanceProfile == null)
            return null;

        foreach (var item in _hands.EnumerateHeld(user))
        {
            if (IsMedievalShield(item))
                return item;
        }
        return CanUseNpcIntrinsicShield(user) && npc.IntrinsicShield ? user : null;
    }

    private bool CanUseNpcIntrinsicShield(EntityUid user) =>
        HasComp<ActiveNPCComponent>(user) || HasComp<NpcPlayerCombatComponent>(user);

    private bool IsNpcIntrinsicShield(EntityUid user, EntityUid item) =>
        user == item && CanUseNpcIntrinsicShield(user) &&
        TryComp<NpcDefenseComponent>(user, out var npc) && npc.IntrinsicShield;

    private bool HasStanceShield(EntityUid user, EntityUid shield) =>
        IsNpcIntrinsicShield(user, shield) || _hands.IsHolding(user, shield, out _);

    private ActiveBlockSource? ResolveActiveBlock(EntityUid user, EntityUid item)
    {
        var npc = CompOrNull<NpcDefenseComponent>(user);
        if (npc?.BlockProfile is { } id)
        {
            if (!IsMedievalShield(item) && !HasComp<MeleeWeaponComponent>(item))
                return null;

            return new ActiveBlockSource(null, _prototypes.Index(id), npc.BlockWindow, npc.BlockCooldown, npc.BlockArc);
        }

        if (TryComp<NpcPlayerCombatComponent>(user, out var controlled))
        {
            if (item != user)
                return GetProfile(item) is { } heldProfile ? new ActiveBlockSource(heldProfile) : null;
            return controlled.FallbackBlockProfile is { } fallback
                ? new ActiveBlockSource(_prototypes.Index(fallback))
                : null;
        }

        if (npc != null)
            return null;

        return GetProfile(item) is { } profile ? new ActiveBlockSource(profile) : null;
    }

    private readonly record struct ActiveBlockSource(MedievalBlockProfilePrototype? ItemProfile,
        NpcActiveBlockProfilePrototype? NpcProfile = null, float NpcWindow = 0f, float NpcCooldown = 0f, float NpcArc = 0f)
    {
        public int SelectionPriority => ItemProfile?.SelectionPriority ?? 0;
        public float Window => ItemProfile?.Window ?? NpcWindow;
        public float ArcDegrees => ItemProfile?.ArcDegrees ?? NpcArc;

        public MedievalBlockProfilePrototype CreateProfile()
        {
            if (ItemProfile is { } profile)
                return profile;

            var preset = NpcProfile!;
            return new MedievalBlockProfilePrototype
            {
                BruteResistance = preset.PhysicalResistance,
                PoiseResistance = preset.PoiseResistance,
                TurningMultiplier = 1f - (preset.TurningPenalty ?? 0f),
                Window = NpcWindow,
                Cooldown = NpcCooldown,
                ArcDegrees = NpcArc,
            };
        }
    }

    private EntityUid? GetNpcIntrinsicBlockWeapon(EntityUid user)
    {
        if (!HasComp<MeleeWeaponComponent>(user))
            return null;

        var npc = CompOrNull<NpcDefenseComponent>(user);
        var controlled = CompOrNull<NpcPlayerCombatComponent>(user);
        var hasIntrinsicStance = controlled != null && npc is { IntrinsicShield: true, StanceProfile: not null };
        return npc?.BlockProfile != null || controlled?.FallbackBlockProfile != null || hasIntrinsicStance ? user : null;
    }

    private bool CanToggleIntrinsicStance(EntityUid user, EntityUid item) =>
        user == item && HasComp<NpcPlayerCombatComponent>(user) &&
        CompOrNull<NpcDefenseComponent>(user) is { IntrinsicShield: true, StanceProfile: not null };

    private MedievalBlockProfilePrototype? GetStanceProfile(EntityUid user, EntityUid shield)
    {
        if (!TryComp<NpcDefenseComponent>(user, out var npc))
            return GetProfile(shield);
        if (GetNpcStancePreset(npc) is not { } profile)
            return null;

        return new MedievalBlockProfilePrototype
        {
            BruteResistance = profile.PhysicalResistance,
            PoiseResistance = profile.PoiseResistance,
            ElementalResistance = profile.MagicalResistance,
            ExplosionResistance = profile.ExplosionResistance,
            MovementMultiplier = 1f - profile.MovementPenalty,
            TurningMultiplier = 1f - profile.TurningPenalty,
            ArcDegrees = npc.StanceArc,
            StanceBlocksMovement = shield != user && GetProfile(shield)?.StanceBlocksMovement == true,
        };
    }

    private NpcShieldStanceProfilePrototype? GetNpcStancePreset(NpcDefenseComponent npc) =>
        npc.StanceProfile is { } id ? _prototypes.Index(id) : null;

    private float? GetVisualStanceArc(EntityUid user, EntityUid shield)
    {
        if (!TryComp<NpcDefenseComponent>(user, out var npc))
            return GetProfile(shield)?.ArcDegrees;

        return GetNpcStancePreset(npc) != null ? npc.StanceArc : null;
    }

    private bool NpcCanGuard(EntityUid user)
    {
        if (!HasComp<NpcDefenseComponent>(user) && !HasComp<NpcPlayerCombatComponent>(user))
            return true;

        return CompOrNull<PoiseComponent>(user)?.HasPoiseBreakPenalties != true;
    }

    public void ResetNpcGuard(EntityUid user)
    {
        if (!TryComp<MedievalBlockStateComponent>(user, out var state))
            return;

        if (state.VisualItem is { } item)
            InterruptBlockAttempt(user, item, state.ActiveFrom, _timing.CurTime);
        CloseHeldBlockInput(user, state, _timing.CurTime, _timing.CurTime);
        state.ActiveItem = null;
        if (state.ActiveUntil > _timing.CurTime)
            state.ActiveUntil = _timing.CurTime;
        state.VisualItem = null;
        if (state.StanceShield is { } shield)
            LowerStance(user, shield);
        Changed(user, state);
    }

    public int GetGuardArc(EntityUid user, MedievalBlockProfilePrototype? profile) =>
        profile == null ? 0 : HasComp<NpcDefenseComponent>(user)
            ? NpcGuardArc(profile.ArcDegrees)
            : MedievalCombatAimSystem.GuardCoverage(profile.ArcDegrees);

    private int GetGuardDisplayWidth(EntityUid user, float arc) =>
        MedievalCombatAimSystem.GuardCoverage(HasComp<NpcDefenseComponent>(user) ? NpcGuardArc(arc) : arc);

    private static int NpcGuardArc(float arc) => (int)Math.Clamp(arc, 0f, 360f);
}
