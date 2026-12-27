using System.Linq;
using System.Threading.Tasks;
using Content.Server.MedievalDigger.Components;
using Content.Server.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Destructible;
using Content.Shared.DoAfter;
using Content.Shared.Explosion;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Verbs;
using Robust.Shared.Maths;

namespace Content.Server.Imperial.Medieval.Mine;

public sealed partial class DeepMineSystem
{
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    private static readonly string[] Runes = ["deep-mine-rune-sun", "deep-mine-rune-hammer", "deep-mine-rune-wave"];

    private void InitializeDigging()
    {
        SubscribeLocalEvent<DeepMineRockComponent, DestructionEventArgs>(Extract);
        SubscribeLocalEvent<DeepMineRockComponent, GetExplosionResistanceEvent>(Blast);
        SubscribeLocalEvent<DeepMineRockComponent, GetVerbsEvent<AlternativeVerb>>(RockVerbs);
        SubscribeLocalEvent<DeepMineDeviceComponent, ActivateInWorldEvent>(UseDevice);
        SubscribeLocalEvent<DeepMineDeviceComponent, UseInHandEvent>(UseWard);
        SubscribeLocalEvent<DeepMineDeviceComponent, InteractUsingEvent>(ToolDevice);
        SubscribeLocalEvent<DeepMineDeviceComponent, GetVerbsEvent<AlternativeVerb>>(DeviceVerbs);
        SubscribeLocalEvent<DeepMineBoardComponent, InteractUsingEvent>(LoadWeight);
    }

    private void Blast(EntityUid uid, DeepMineRockComponent rock, ref GetExplosionResistanceEvent args) =>
        rock.Blast = Now;

    private void Extract(EntityUid uid, DeepMineRockComponent rock, DestructionEventArgs args)
    {
        if (rock.Spent || Below(uid) is not { } l || !l.Rocks.TryGetValue(rock.Cell, out var current) || current != uid)
            return;
        rock.Spent = true;
        var p = rock.Cell;
        var ore = l.Plan.Deposits[p];
        var blast = rock.Blast == Now;
        var w = l.Wings[MinePlan.Side(p)];
        l.Rocks.Remove(p);
        if (rock.Chalk is { } mark)
            QueueDel(mark);
        if (!rock.Vein && ore != MineOre.Stone)
        {
            PlaceRock(l, p, true);
            if (ore == MineOre.Topaz)
            {
                var vein = Comp<DeepMineRockComponent>(l.Rocks[p]);
                if (!_shift.SampleReserved && _lookup.GetEntitiesInRange(l.At(p), 2.5f, LookupFlags.Dynamic).Any(Miner) &&
                    EntityQuery<FactionDataContainerComponent>().Any(data =>
                        data.Goals.TryGetValue("Miner", out var stages) && stages.Any(stage => stage.Active &&
                            stage.Completer is FactionFieldGoal { Done: false } goal && goal.Materials.ContainsKey("MedievalTopazOre"))))
                    vein.Raw = _shift.SampleReserved = true;
                _popup.PopupEntity(vein.Raw ? Loc.GetString("deep-mine-topaz-samples") :
                    Loc.GetString("deep-mine-topaz-gem"), uid);
            }
        }
        else if (!blast || ore != MineOre.Stone)
        {
            var raw = ore == MineOre.Topaz && rock.Raw;
            var count = ore switch
            {
                MineOre.Iron or MineOre.Coal => _random.Next(6, 11),
                MineOre.Silver or MineOre.Gold => _random.Next(1, 4),
                MineOre.Astrolit => _random.Next(4, 7),
                _ => raw ? 2 : 1,
            };
            Drop(raw ? "MedievalTopazOre" : Loot[(int) ore], l.At(p), count);
        }
        if (!blast || w.LastBlast != Now)
        {
            if (blast)
                w.LastBlast = Now;
            AddStress(l, p, blast ? 30 : rock.Vein ? 3 : l.Plan.Bearing.Contains(p) ? 24 :
                l.Depth >= 4 && _shift.Weak && Now >= _shift.Warning ? 6 : 4);
        }
        Disturb(l, p);
    }

    private bool Pick(EntityUid user) => _hands.EnumerateHeld(user).Any(e => HasComp<MedievalDiggerInstrumentComponent>(e));

    private void RockVerbs(Entity<DeepMineRockComponent> rock, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !Pick(user) || Below(rock.Owner) is not { } l)
            return;
        args.Verbs.Add(new AlternativeVerb { Text = Loc.GetString("deep-mine-sound-rock"), Act = () => Listen(rock, user, l) });
        if (Miner(user))
            foreach (var (icon, name) in Signs)
                args.Verbs.Add(new AlternativeVerb { Text = Loc.GetString("deep-mine-chalk", ("sign", Loc.GetString(name))), Act = () =>
                {
                    if (Reach(user, rock.Owner) && Miner(user))
                        Mark(l, user, icon);
                } });
        if (rock.Comp.Vein && l.Plan.Deposits[rock.Comp.Cell] == MineOre.Topaz)
            args.Verbs.Add(new AlternativeVerb
            {
                Text = rock.Comp.Raw ? Loc.GetString("deep-mine-cut-topaz") : Loc.GetString("deep-mine-take-samples"),
                Act = () =>
                {
                    if (!Reach(user, rock.Owner) || !Pick(user))
                        return;
                    rock.Comp.Raw = !rock.Comp.Raw;
                    Say(user, rock.Comp.Raw ? Loc.GetString("deep-mine-yield-samples") : Loc.GetString("deep-mine-yield-gem"));
                },
            });
    }

    private async Task<bool> Work(EntityUid user, EntityUid target, float seconds)
    {
        if (!Reach(user, target))
            return false;
        var action = new DoAfterArgs(EntityManager, user, seconds, new AwaitedDoAfterEvent(), null, target)
            { BreakOnMove = true, BreakOnDamage = true, NeedHand = true };
        return await _doAfter.WaitDoAfter(action) == DoAfterStatus.Finished && Reach(user, target);
    }

    private async void Listen(Entity<DeepMineRockComponent> rock, EntityUid user, Level l)
    {
        if (!await Work(user, rock.Owner, 2) || !Pick(user))
            return;
        var p = rock.Comp.Cell;
        var d = p - Cell(user);
        var dir = Math.Abs(d.Y) > Math.Abs(d.X) ? new Vector2i(0, Math.Sign(d.Y)) : new Vector2i(d.X < 0 ? -1 : 1, 0);
        var side = MinePlan.Side(p);
        var length = l.Plan.Benefits[side] == MineBoon.Echo ? 8 : 5;
        var hint = Loc.GetString("deep-mine-echo-solid");
        var sound = "wooden-hit";
        var found = false;
        var hollow = false;
        for (var i = 0; i < length && !found; i++)
        for (var offset = -1; offset <= 1; offset++)
        {
            var q = p + dir * i + new Vector2i(-dir.Y, dir.X) * offset;
            if (!l.Rocks.ContainsKey(q))
            {
                hollow |= l.Plan.Floor.Contains(q);
                continue;
            }
            var ore = l.Plan.Deposits[q];
            if (ore == MineOre.Stone)
                continue;
            (hint, sound) = ore switch
            {
                MineOre.Coal => (Loc.GetString("deep-mine-echo-coal"), "repair_stone_use"),
                MineOre.Iron or MineOre.Silver or MineOre.Gold => (Loc.GetString("deep-mine-echo-metal"), "craft_iron"),
                _ => (Loc.GetString("deep-mine-echo-crystal"), "soft_bell_ding"),
            };
            hint = Loc.GetString(i < 2 ? "deep-mine-echo-near" : i == 2 ? "deep-mine-echo-mid" : "deep-mine-echo-far",
                ("tone", hint));
            found = true;
            break;
        }
        if (!found && hollow)
            (hint, sound) = (Loc.GetString("deep-mine-echo-hollow"), "stone_step1");
        rock.Comp.SoundedFrom ??= dir;
        if (l.Plan.Risks[side].Contains(MineThreat.FalseEcho) && rock.Comp.SoundedFrom == dir)
            hint = Loc.GetString("deep-mine-echo-false", ("hint", hint));
        if (l.Plan.Bearing.Contains(p) && !rock.Comp.Vein)
            hint = Loc.GetString("deep-mine-echo-bearing", ("hint", hint));
        if (l.Depth == 1 && _shift.Open == 1)
            hint = Loc.GetString(Math.Abs(_shift.Seed % 2) == 0 ? "deep-mine-echo-capstan-west" :
                "deep-mine-echo-capstan-east", ("hint", hint));
        if (rock.Comp.Chalk is not { } chalk || !Exists(chalk))
            rock.Comp.Chalk = Spawn(found ? "MedievalMineTrace" : "MedievalMineDust", l.At(p));
        Say(user, hint);
        Sound(rock.Owner, sound);
    }

    private void LoadWeight(Entity<DeepMineBoardComponent> board, ref InteractUsingEvent args)
    {
        if (args.Handled || !Reach(args.User, board.Owner))
            return;
        args.Handled = true;
        if (board.Comp.Depth != 2 || _shift.Open != 2 || Below(board.Owner) is not { } l ||
            !_hands.IsHolding(args.User, args.Used) || !l.Weights.Contains(args.Used))
        {
            ShowBoard(board, args.User);
            return;
        }
        var i = Array.IndexOf(l.Weights, args.Used);
        if (!l.Found.Add(i))
            return;
        QueueDel(args.Used);
        Sound(board.Owner, "craft_iron");
        if (l.Found.Count == 2)
            Unlock(3);
        else
            Say(args.User, Loc.GetString("deep-mine-weight-attached"));
    }

    private void Unlock(int depth)
    {
        if (_shift.Open != depth - 1)
            return;
        _shift.Open = depth;
        if (depth == 2)
            Schedule();
        News(Loc.GetString("deep-mine-level-unlocked", ("level", LevelName(depth))));
        Sound(Stop(depth - 1));
    }

    private void UseWard(EntityUid uid, DeepMineDeviceComponent device, UseInHandEvent args)
    {
        if (!args.Handled && device.Kind == MineDevice.Ward)
        {
            args.Handled = true;
            Operate((uid, device), args.User);
        }
    }

    private void UseDevice(Entity<DeepMineDeviceComponent> device, ref ActivateInWorldEvent args)
    {
        if (args.Handled)
            return;
        args.Handled = true;
        Operate(device, args.User);
    }

    private void ToolDevice(Entity<DeepMineDeviceComponent> device, ref InteractUsingEvent args)
    {
        if (args.Handled || device.Comp.Kind is MineDevice.Support or MineDevice.Ward)
            return;
        args.Handled = true;
        Operate(device, args.User);
    }

    private void DeviceVerbs(Entity<DeepMineDeviceComponent> device, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;
        var u = args.User;
        if (device.Comp.Kind is MineDevice.Support or MineDevice.Rubble)
            args.Verbs.Add(new AlternativeVerb { Text = Loc.GetString("deep-mine-tap"), Act = () => Tap(device, u) });
        if (device.Comp.Kind == MineDevice.Ladder && Below(device.Owner) is { } stop && stop.Depth < _shift.Open)
            args.Verbs.Add(new AlternativeVerb { Text = Loc.GetString("deep-mine-descend"), Act = () =>
            {
                if (Reach(u, device.Owner))
                    Travel(u, stop.Depth, stop.Depth + 1, true, device.Owner);
            } });
        if (device.Comp.Kind != MineDevice.Support)
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString(device.Comp.Kind switch
                {
                    MineDevice.Ladder => "deep-mine-ascend",
                    MineDevice.Rubble => "deep-mine-clear-rubble",
                    _ => "deep-mine-use",
                }),
                Act = () => Operate(device, u),
            });
        if (Miner(u) && Below(device.Owner) is { } l)
            foreach (var (icon, name) in Signs)
                args.Verbs.Add(new AlternativeVerb { Text = Loc.GetString("deep-mine-chalk", ("sign", Loc.GetString(name))), Act = () =>
                {
                    if (Reach(u, device.Owner) && Miner(u))
                        Mark(l, u, icon);
                } });
    }

    private async void Operate(Entity<DeepMineDeviceComponent> device, EntityUid user)
    {
        var (uid, d) = device;
        if (!Reach(user, uid))
            return;
        if (d.Kind == MineDevice.Ward)
        {
            if (!_shift.Wards.ContainsKey(uid))
            {
                _shift.Wards[uid] = Now + Sec(90);
                Sound(uid);
                Say(user, Loc.GetString("deep-mine-ward-active"));
            }
            return;
        }
        if (Below(uid) is not { } l)
            return;
        var i = d.Index;
        var w = l.Wings[Math.Min(1, i)];
        Sound(uid, "repair_stone_use");
        switch (d.Kind)
        {
            case MineDevice.Ladder: Travel(user, l.Depth, l.Depth - 1, true, uid); break;
            case MineDevice.Support: Tap(device, user); break;
            case MineDevice.Rubble:
                var pick = Pick(user);
                if (await Work(user, uid, pick ? 5 : 15) && (!pick || Pick(user)))
                {
                    l.Debris.Remove(Cell(uid));
                    QueueDel(uid);
                }
                break;
            case MineDevice.Capstan:
                if (l.Debris.Keys.Any(p => Dist(Cell(uid), p) == 1))
                {
                    Say(user, Loc.GetString("deep-mine-capstan-blocked"));
                    return;
                }
                Say(user, Loc.GetString("deep-mine-repair-box"));
                if (_shift.Open == 1 && await Work(user, uid, 8))
                {
                    Unlock(2);
                    QueueDel(uid);
                }
                break;
            case MineDevice.Sluice:
                if (l.Divert > Now)
                    return;
                l.River = i;
                l.Divert = Now + Sec(20);
                News(Loc.GetString("deep-mine-sluice-open", ("side", SideName(i))));
                break;
            case MineDevice.Rune:
                l.Found.Add(i);
                Say(user, Loc.GetString("deep-mine-rune-imprint",
                    ("number", i + 1), ("rune", Loc.GetString(Runes[l.Pattern[i]]))));
                break;
            case MineDevice.Seal:
                l.Found.Add(i);
                Say(user, Loc.GetString("deep-mine-seals-found", ("count", l.Found.Count)));
                break;
            case MineDevice.Heart:
                Say(user, l.Found.Count < 2 ? Loc.GetString("deep-mine-read-seals") : Loc.GetString("deep-mine-decide-at-board"));
                break;
            case MineDevice.Vent:
                if (!w.Vent && await Work(user, uid, 4))
                {
                    w.Vent = true;
                    Say(user, Loc.GetString("deep-mine-vented"));
                    QueueDel(uid);
                }
                break;
            case MineDevice.Ground:
                if (_hands.GetActiveItem(user) is not { } bar || MetaData(bar).EntityPrototype?.ID != "MedievalIronIngot")
                {
                    Say(user, Loc.GetString("deep-mine-need-iron"));
                    return;
                }
                if (!Spend(bar, 1))
                    return;
                w.Ground = true;
                QueueDel(uid);
                break;
            case MineDevice.Cocoon:
                Spawn("MedievalMobSpiderCave", Transform(uid).Coordinates);
                QueueDel(uid);
                break;
            case MineDevice.Journal:
                w.Journal = true;
                Say(user, Loc.GetString("deep-mine-journal-found"));
                break;
            case MineDevice.Shortcut:
                OpenCut(l, i);
                QueueDel(uid);
                break;
            default: ResolveIncident(l, device, user); break;
        }
    }

    private bool Spend(EntityUid item, int amount)
    {
        if (EntityManager.IsQueuedForDeletion(item))
            return false;
        if (TryComp<Content.Shared.Stacks.StackComponent>(item, out var stack))
            return stack.Count >= amount && _stacks.Use(item, amount, stack);
        if (amount != 1)
            return false;
        QueueDel(item);
        return true;
    }
}
