using Content.Shared.Actions;
using Content.Shared.Bed;
using Content.Shared.Bed.Components;
using Content.Shared.Bed.Sleep;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Diet; // imperial medieval
using Content.Shared.Imperial.Medieval.Skills;
using Content.Shared.Mobs.Systems;
using Content.Shared.Inventory;
using Content.Shared.Popups;
using Content.Shared.Armor.Components;
using Content.Shared.Imperial.Medieval.NeedSleep;

namespace Content.Server.Bed
{
    public sealed class BedSystem : SharedBedSystem
    {
        [Dependency] private readonly SharedActionsSystem _actionsSystem = default!;
        [Dependency] private readonly InventorySystem _inventorySystem = default!;
        [Dependency] private readonly SharedPopupSystem _popup = default!;
        [Dependency] private readonly DamageableSystem _damageableSystem = default!;
        [Dependency] private readonly MobStateSystem _mobStateSystem = default!;
        [Dependency] private readonly SharedMedievalDietBonusSystem _diet = default!; // imperial medieval

        private EntityQuery<SleepingComponent> _sleepingQuery;

        public override void Initialize()
        {
            SubscribeLocalEvent<HealOnBuckleComponent, StrappedEvent>(OnStrapped);

            base.Initialize();

            _sleepingQuery = GetEntityQuery<SleepingComponent>();
        }

        public override void Update(float frameTime)
        {
            base.Update(frameTime);

            var query = EntityQueryEnumerator<HealOnBuckleHealingComponent, HealOnBuckleComponent, StrapComponent>();
            while (query.MoveNext(out var uid, out _, out var bedComponent, out var strapComponent))
            {
                if (Timing.CurTime < bedComponent.NextHealTime)
                    continue;

                bedComponent.NextHealTime += TimeSpan.FromSeconds(bedComponent.HealTime);

                if (strapComponent.BuckledEntities.Count == 0)
                    continue;

                foreach (var healedEntity in strapComponent.BuckledEntities)
                {
                    if (_mobStateSystem.IsDead(healedEntity))
                        continue;

                    var damage = bedComponent.Damage;

                    if (_sleepingQuery.HasComp(healedEntity))
                    {
                        damage *= bedComponent.SleepMultiplier;
                        // imperial medieval
                        var bonus = _diet.GetBonus(healedEntity, MedievalDietBonus.SleepHealing);
                        if (bonus != 0f)
                            damage += DamageSpecifier.GetNegative(damage) * bonus;
                    }

                    _damageableSystem.TryChangeDamage(healedEntity, damage, true, origin: uid);
                }
            }
        }

        // imperial medieval sleep start
        private void OnStrapped(Entity<HealOnBuckleComponent> bed, ref StrappedEvent args)
        {
            if (HasComp<HealOnBuckleHealingComponent>(bed))
                return;

            if (!TryComp<NeedSleepComponent>(args.Buckle.Owner, out var needSleepComponent))
                return;

            EnsureComp<HealOnBuckleHealingComponent>(bed);

            bed.Comp.NextHealTime = Timing.CurTime + TimeSpan.FromSeconds(bed.Comp.HealTime);
            _actionsSystem.AddAction(args.Buckle, ref bed.Comp.SleepAction, SleepingSystem.SleepActionId, bed);

            if (TryComp<SkillsComponent>(args.Buckle, out var skills) &&
                skills.Levels.TryGetValue(SharedSkillsSystem.VitalityId, out var vitality))
            {
                var cooldown = Math.Max(0, 10 - (vitality - 10) * 0.5 - needSleepComponent.CurrentSleepStage);
                _actionsSystem.SetCooldown(bed.Comp.SleepAction, TimeSpan.FromSeconds(cooldown));
            }

            Dirty(bed);
        }
        // imperial medieval sleep end
    }
}
