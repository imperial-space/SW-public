using Content.Shared.Mobs;
using Content.Shared.Imperial.Medieval.Additions;
using Robust.Shared.Map;

namespace Content.Server.Imperial.Medieval.MiniBoss;

public sealed class ClearEntitiesOnDeathSystem : EntitySystem
{
    [Dependency] private readonly EntityLookupSystem _lookup = default!;

    private readonly HashSet<EntityUid> _intersecting = new();
    private bool _isClearing;

    public override void Initialize()
    {
        base.Initialize();
        // 1. Ловим смерть моба
        SubscribeLocalEvent<ClearEntitiesOnDeathComponent, MobStateChangedEvent>(OnMobStateChanged);
        // 2. Ловим полное удаление (Destructible / Админ удаление)
        SubscribeLocalEvent<ClearEntitiesOnDeathComponent, EntityTerminatingEvent>(OnEntityTerminating);
        // 3. Ловим срабатывание таймера MedievalTimedDespawn
        SubscribeLocalEvent<MedievalTimedDespawnComponent, ComponentShutdown>(OnTimedDespawnShutdown);
    }

    private void OnMobStateChanged(EntityUid uid, ClearEntitiesOnDeathComponent comp, MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
        {
            Log.Info($"[ClearEntities] Сработала смерть (MobState.Dead) для {ToPrettyString(uid)}");
            ClearEntities(uid, comp);
        }
    }

    private void OnEntityTerminating(EntityUid uid, ClearEntitiesOnDeathComponent comp, ref EntityTerminatingEvent args)
    {
        if (Deleted(uid))
            return;

        Log.Info($"[ClearEntities] Сработало удаление (EntityTerminating) для {ToPrettyString(uid)}");
        ClearEntities(uid, comp);
    }

    private void OnTimedDespawnShutdown(EntityUid uid, MedievalTimedDespawnComponent despawnComp, ComponentShutdown args)
    {
        // Если у сущности, которая исчезает по таймеру, есть компонент очистки
        if (TryComp<ClearEntitiesOnDeathComponent>(uid, out var clearComp))
        {
            Log.Info($"[ClearEntities] Сработал таймер MedievalTimedDespawn для {ToPrettyString(uid)}");
            ClearEntities(uid, clearComp);
        }
    }

    private void ClearEntities(EntityUid uid, ClearEntitiesOnDeathComponent comp)
    {
        if (_isClearing)
            return;

        _isClearing = true;

        var xform = Transform(uid);
        var coords = xform.Coordinates;

        _intersecting.Clear();
        _lookup.GetEntitiesInRange(coords, comp.Radius, _intersecting, LookupFlags.Dynamic | LookupFlags.Static);

        Log.Info($"[ClearEntities] Ищем в радиусе {comp.Radius}. Найдено сущностей: {_intersecting.Count}");

        var deletedCount = 0;

        foreach (var ent in _intersecting)
        {
            if (ent == uid)
                continue;

            if (!TryComp<MetaDataComponent>(ent, out var meta) || meta.EntityPrototype == null)
                continue;

            // ВЫВОДИМ ВСЕ ПРОТОТИПЫ В РАДИУСЕ, ЧТОБЫ НАЙТИ НУЖНЫЙ ID
            Log.Info($"[ClearEntities] Рядом найден: {meta.EntityPrototype.ID}");

            if (comp.PrototypesToClear.Contains(meta.EntityPrototype.ID))
            {
                Log.Info($"[ClearEntities] УДАЛЯЕМ: {meta.EntityPrototype.ID} ({ent})");
                QueueDel(ent);
                deletedCount++;
            }
        }

        Log.Info($"[ClearEntities] Очистка завершена. Удалено: {deletedCount}");

        _isClearing = false;
    }
}