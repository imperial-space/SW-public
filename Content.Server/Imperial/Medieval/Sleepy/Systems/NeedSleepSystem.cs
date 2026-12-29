using Content.Server.Bed;
using Content.Server.Chat.Systems;
using Content.Server.Imperial.Medieval.NeedSleep;
using Content.Server.NeedSleep;
using Content.Server.NeedSleep.Components;
using Content.Shared.Alert;
using Content.Shared.Bed.Sleep;
using Content.Shared.Chat;
using Content.Shared.Examine;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.NeedSleep;

public sealed partial class NeedSleepSystem : SharedNeedSleepSystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly AlertsSystem _alerts = default!;
    [Dependency] private readonly ChatSystem _chatSystem = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movementSpeedModifier = default!;
    [Dependency] private readonly BedSystem _bedSystem = default!;
    [Dependency] private readonly SleepingSystem _sleepingSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<NeedSleepComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<NeedSleepClearComponent, ComponentStartup>(OnClearStart);
        SubscribeLocalEvent<NeedNoSleepComponent, ComponentStartup>(OnInsomniaStart);
        SubscribeLocalEvent<NeedSleepComponent, NeedSleepAlertClickEvent>(OnAlertClick);
    }

    private void OnClearStart(EntityUid uid, NeedSleepClearComponent component, ComponentStartup args)
    {
        if (TryComp<NeedSleepComponent>(uid, out var need))
            need.SleepLevelPerUpdate *= 0.7f;
    }

    private void OnInsomniaStart(EntityUid uid, NeedNoSleepComponent component, ComponentStartup args)
    {
        if (TryComp<NeedSleepComponent>(uid, out var need))
            need.SleepLevelPerUpdate *= 1.4f;
    }

    private void OnExamine(Entity<NeedSleepComponent> ent, ref ExaminedEvent args)
    {
        var sleepStage = GetSleepStage(ent.Comp);

        if (sleepStage >= 3)
            args.PushMarkup(Loc.GetString("medieval-needsleep-sleepyeyes"));
    }

    private void OnAlertClick(Entity<NeedSleepComponent> ent, ref NeedSleepAlertClickEvent args)
    {
        var sleepStage = GetSleepStage(ent.Comp);

        if (sleepStage == 3)
        {
            if (_bedSystem.CheckEquippedArmor(ent, "outerClothing") ||
                _bedSystem.CheckEquippedArmor(ent, "head"))
            {
                _popup.PopupEntity(Loc.GetString("medieval-bed-armor-prevent-sleep"), ent);
            }
            else
                _sleepingSystem.TrySleeping(ent.Owner);
        }

        if (sleepStage == 4)
            _sleepingSystem.TrySleeping(ent.Owner);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<NeedSleepComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (!comp.Enabled)
                continue;

            if (_timing.CurTime < comp.NextUpdate)
                continue;

            comp.NextUpdate = _timing.CurTime + TimeSpan.FromSeconds(comp.UpdateInterval);

            Entity<NeedSleepComponent> ent = (uid, comp);
            var isSleeping = HasComp<SleepingComponent>(uid);

            var ev = new GetSleepLevelModifiersEvent(isSleeping);
            RaiseLocalEvent(uid, ref ev);

            var sleepChange = (isSleeping ? -comp.SleepRegenPerUpdate : comp.SleepLevelPerUpdate) * ev.Modifier;
            var newSleepLevel = Math.Clamp(comp.SleepLevel + sleepChange, 0f, comp.MaxSleepLevel);

            if (!MathHelper.CloseTo(comp.SleepLevel, newSleepLevel))
            {
                comp.SleepLevel = newSleepLevel;
                Dirty(ent);
            }

            var sleepStage = GetSleepStage(comp);
            ent.Comp.CurrentSleepStage = sleepStage;

            TryShowAlert(ent, sleepStage);
            ApplySleepEffects(ent, sleepStage, isSleeping);

            if (!isSleeping)
            {
                TryShowEmote(ent, sleepStage);
                TryShowPopup(ent, sleepStage);
            }

            comp.LastSleepStage = sleepStage;
        }
    }

    private void TryShowAlert(Entity<NeedSleepComponent> ent, short sleepStage)
    {
        if (sleepStage != -1)
            _alerts.ShowAlert(ent.Owner, ent.Comp.TiredAlert, sleepStage);
        else
            _alerts.ClearAlert(ent.Owner, ent.Comp.TiredAlert);
    }

    private void TryShowEmote(Entity<NeedSleepComponent> ent, short sleepStage)
    {
        if (ent.Comp.Emotes.Count > 0 &&
            sleepStage >= 3 &&
            _random.Prob(ent.Comp.SleepLevel / 450f))
        {
            var emote = _random.Pick(ent.Comp.Emotes);
            _chatSystem.TryEmoteWithChat(ent, emote, ChatTransmitRange.Normal);
        }
    }

    private void TryShowPopup(Entity<NeedSleepComponent> ent, short sleepStage)
    {
        if (ent.Comp.LastSleepStage != sleepStage &&
            sleepStage == 3)
        {
            _popup.PopupEntity(Loc.GetString("medieval-needsleep-canClickAlert"), ent, ent, PopupType.Small);
        }

        if (sleepStage == 4)
            _popup.PopupEntity(Loc.GetString("medieval-needsleep-sleepphonk"), ent, ent, PopupType.LargeCaution);
    }

    private void ApplySleepEffects(Entity<NeedSleepComponent> ent, short sleepStage, bool isSleeping)
    {
        if (ent.Comp.LastSleepStage != sleepStage)
            _movementSpeedModifier.RefreshMovementSpeedModifiers(ent);

        if (!isSleeping && ent.Comp.SleepLevel >= ent.Comp.MaxSleepLevel)
            EnsureComp<SleepingComponent>(ent);
    }
}
