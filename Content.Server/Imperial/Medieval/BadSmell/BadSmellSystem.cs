using Content.Server.BadSmell.Components;
using Content.Shared.Examine;
using Robust.Shared.Map;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Random;
using Robust.Shared.Audio;
using Robust.Shared.Timing;
using Content.Shared.Popups;
using Content.Shared.Alert;
using Content.Shared.Mobs.Systems;
using Content.Shared.Inventory;
using Content.Shared.BadSmell;
using Robust.Server.GameObjects;
using Robust.Shared.Map.Components;
using Content.Shared.Maps;
using Content.Shared.Clothing.Components;
using Content.Shared.Imperial.Medieval.Perfume;

namespace Content.Server.BadSmell
{
    public sealed partial class BadSmellSystem : EntitySystem
    {
        [Dependency] private readonly EntityLookupSystem _lookup = default!;
        [Dependency] internal readonly IEntityManager _entityManager = default!;
        [Dependency] internal readonly IMapManager _mapManager = default!;
        [Dependency] protected readonly SharedAudioSystem _audio = default!;
        [Dependency] private readonly IGameTiming _timing = default!;
        [Dependency] private readonly SharedPopupSystem _popup = default!;
        [Dependency] private readonly IRobustRandom _random = default!;
        [Dependency] private readonly AlertsSystem _alerts = default!;
        [Dependency] private readonly MobStateSystem _mobState = default!;
        [Dependency] private readonly MapSystem _map = default!;
        [Dependency] private readonly ITileDefinitionManager _tile = default!;
        [Dependency] private readonly AppearanceSystem _appearance = default!;

        private const float CheckWashInterval = 20f; // Проверять "мытье" раз в 20 секунд

        //private readonly Dictionary<EntityUid, float> _cachedWashValues = new(); // Кэш значений "мытья"
        private readonly Dictionary<EntityUid, TimeSpan> _nextSoundPlayTime = new(); // Таймеры для звуков


        public override void Initialize()
        {
            base.Initialize();
            SubscribeLocalEvent<BadSmellComponent, ExaminedEvent>(OnExamine);
            SubscribeLocalEvent<BadSmelClearComponent, ComponentStartup>(OnClear);
            SubscribeLocalEvent<BadSmellComponent, ComponentStartup>(OnStart);

            //Подписываемся на добавление/удаление компонента, чтобы начать/остановить обработку
            SubscribeLocalEvent<BadSmellComponent, ComponentShutdown>(OnBadSmellRemoved);
            SubscribeLocalEvent<ClothingComponent, InventoryRelayedEvent<CleaningActionEvent>>(Cleaning);

            //Пример: событие, которое может менять "грязность" (замените на актуальное событие вашей игры)
            //SubscribeLocalEvent<CleaningActionEvent>(OnCleaningAction);
        }

        private void OnBadSmellRemoved(EntityUid uid, BadSmellComponent component, ComponentShutdown args)
        {
            //_cachedWashValues.Remove(uid);
            _nextSoundPlayTime.Remove(uid);
            _alerts.ClearAlert(uid, component.SmellAlert); // Убираем алерт при удалении компонента
        }
        private void Cleaning(EntityUid uid, ClothingComponent component, ref InventoryRelayedEvent<CleaningActionEvent> args)
        {
            args.Args.CleaningAmount *= 0.75f;
        }


        //  Пример обработки события "очистки" (замените CleaningActionEvent на реальное событие)
        /* private void OnCleaningAction(CleaningActionEvent ev, EntityUid uid, BadSmellComponent component)
         {
             // Обновляем запах на основании действия очистки
             component.SmellLevel -= ev.CleaningAmount;
             if (component.SmellLevel < 0)
                 component.SmellLevel = 0;

             //Запускаем UpdateSmell для этой сущности
             UpdateSmell(uid, component);
         }*/


        private void OnStart(EntityUid uid, BadSmellComponent component, ComponentStartup args)
        {
            _nextSoundPlayTime[uid] = _timing.CurTime; // Инициализируем таймер звука
            var alertLevel = GetAlertLevel(uid);
            if (alertLevel != -1)
                _alerts.ShowAlert(uid, component.SmellAlert, alertLevel);
            if (TryComp<BadSmellRaceModifierComponent>(uid, out var race))
                component.GrowTemp *= race.Modifier;
        }

        private void OnClear(EntityUid uid, BadSmelClearComponent component, ComponentStartup args)
        {
            if (TryComp<BadSmellComponent>(uid, out var feel))
                feel.GrowTemp = feel.GrowTemp / 2f;
        }

        private void OnExamine(EntityUid uid, BadSmellComponent component, ExaminedEvent args)
        {
            if (TryComp<BadSmellFeelComponent>(args.Examiner, out var feel) && !feel.DescEnabled)
            {
                args.PushMarkup(Loc.GetString("bad-smell-cannot-smell"));
                return;
            }

            var ev = new BadSmellBeforeExamineEvent();
            RaiseLocalEvent(uid, ev);

            if (ev.Cancelled)
                return;

            if (ev.Scents.Count > 0)
            {
                var line = string.Join(", ", ev.Scents);
                args.PushMarkup(Loc.GetString("bad-smell-scents-line", ("scents", line)));
                return;
            }

            var alertLevel = GetAlertLevel(uid);
            var ratio = component.MaxSmellLevel > 0f
                ? component.SmellLevel / component.MaxSmellLevel
                : 0f;

            if (alertLevel is 1 or 2)
                args.PushMarkup(Loc.GetString("bad-smell-level-moderate"));
            else if (alertLevel >= 3)
                args.PushMarkup(Loc.GetString("bad-smell-level-heavy"));
            else if (ratio < 0.25f)
                args.PushMarkup(Loc.GetString("bad-smell-level-fresh"));
        }

        TimeSpan _startTime = TimeSpan.FromSeconds(0f);
        TimeSpan _endTime = TimeSpan.FromSeconds(0f);
        TimeSpan _reloadTime = TimeSpan.FromSeconds(25f);

        public override void Update(float frameTime)
        {
            base.Update(frameTime);

            var curTime = _timing.CurTime;

            if (curTime > _endTime)
            {
                _startTime = _timing.CurTime;
                _endTime = _startTime + _reloadTime;

                foreach (var comp in EntityManager.EntityQuery<BadSmellComponent>())
                {
                    UpdateSmell(comp.Owner, comp, curTime);
                }
            }

        }

        //Выделяем логику обновления запаха в отдельный метод
        private void UpdateSmell(EntityUid uid, BadSmellComponent comp, TimeSpan curTime)
        {

            var xform = Transform(uid);
            var coords = xform.Coordinates;
            var clearvalue = CheckWash(coords);
            if (clearvalue > 0)
            {
                var ev = new CleaningActionEvent(comp.WashTemp);
                RaiseLocalEvent(uid, ev);
                comp.SmellLevel = Math.Min(Math.Max(comp.SmellLevel - ev.CleaningAmount, clearvalue), comp.SmellLevel);
            }
            else
            {
                var grow = comp.GrowTemp;
                if (xform.GridUid != null && TryComp<MapGridComponent>(xform.GridUid, out var grid))
                    grow *= ((ContentTileDefinition)_tile[_map.GetTileRef(xform.GridUid.Value, grid, coords).Tile.TypeId]).BadSmellModifier;

                comp.SmellLevel += grow;
            }

            if (comp.SmellLevel > comp.MaxSmellLevel)
            {
                comp.SmellLevel = comp.MaxSmellLevel;
                if (_mobState.IsAlive(uid))
                    comp.WorstSmell++;
            }

            if (comp.SmellLevel < 0)
                comp.SmellLevel = 0;

            if (comp.MaxSmellLevel > 0f && comp.SmellLevel / comp.MaxSmellLevel < 0.4f && _mobState.IsAlive(uid))
                comp.BestSmell++;

            PerformSmellEffects(uid, comp, curTime, coords);
        }

        public void PerformSmellEffects(EntityUid uid, BadSmellComponent comp, TimeSpan curTime, EntityCoordinates coords)
        {
            if (HasComp<PerfumeTargetComponent>(uid))
                return;

            var alertLevel = GetAlertLevel(uid);
            if (alertLevel != -1)
                _alerts.ShowAlert(uid, comp.SmellAlert, alertLevel);
            else
                _alerts.ClearAlert(uid, comp.SmellAlert);

            if (comp.IsDirtyVisible)
                _appearance.SetData(uid, BadSmellVisuals.Dirt, Math.Max(0, (int)alertLevel));

            if (alertLevel <= 0)
                return;

            // Звуки проигрываем с ограничением по времени
            if (_random.Prob(alertLevel * 0.2f) && curTime > _nextSoundPlayTime.GetValueOrDefault(uid, TimeSpan.Zero))
            {
                if (comp.IsDirtyVisible)
                    _audio.PlayPvs(new SoundPathSpecifier(comp.EffectSound), uid, AudioParams.Default.WithVolume(20f));
                else
                    _audio.PlayPredicted(new SoundPathSpecifier(comp.EffectSound), uid, uid, AudioParams.Default.WithVolume(20f));

                _nextSoundPlayTime[uid] = curTime + TimeSpan.FromSeconds(5f); // Задержка между звуками
            }

            var popupProb = alertLevel * 0.125f;
            foreach (var entity in _lookup.GetEntitiesInRange<BadSmellFeelComponent>(coords, 3f, flags: LookupFlags.Dynamic))
            {
                if (TryComp<BadSmellFeelComponent>(entity, out var feel) && feel.Enabled && entity.Owner != uid)
                {
                    if (_random.Prob(popupProb))
                        _popup.PopupEntity(Loc.GetString("bad-smell-popup-sharp"), entity, entity, PopupType.LargeCaution);
                }
            }
        }

        public void ApplyStinky(EntityUid uid, float amount, BadSmellComponent? comp = null)
        {
            if (!Resolve(uid, ref comp))
                return;

            comp.SmellLevel = Math.Clamp(comp.SmellLevel + amount, 0f, comp.MaxSmellLevel);

            PerformSmellEffects(uid, comp, _timing.CurTime, Transform(uid).Coordinates);
        }

        public float CheckWash(EntityCoordinates coords)
        {

            foreach (var entity in _lookup.GetEntitiesInRange(coords, 0.3f))
            {
                if (TryComp<BadSmelWashComponent>(entity, out var wash))
                {
                    return wash.MaxWash;
                }

            }
            return 0f;
        }

        public short GetAlertLevel(EntityUid uid)
        {
            if (!TryComp<BadSmellComponent>(uid, out var comp) || comp.MaxSmellLevel <= 0f)
                return -1;

            var ratio = comp.SmellLevel / comp.MaxSmellLevel;
            if (ratio < 0.5f)
                return -1;

            var normalized = (ratio - 0.5f) / 0.5f;
            return (short)Math.Clamp((int)(normalized * 5f), 0, 4);
        }

    }
}
