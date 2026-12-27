using System.Linq;
using Content.Shared.Imperial.Medieval.Diet;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.Diet;

public sealed class MedievalDietUiSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly HungerSystem _hunger = default!;
    [Dependency] private readonly SharedMedievalDietBonusSystem _bonuses = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;

    private MedievalDietWindow? _window;
    private EntityUid? _owner;
    private ProtoId<MedievalDietProfilePrototype>? _shownProfile;
    private bool _shownBloodDiet;
    private bool _shownHungry;

    public event Action<EntityUid>? OnDietStateChanged;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalDietComponent, MedievalDietAlertEvent>(OnAlertClicked);
        SubscribeLocalEvent<MedievalDietComponent, AfterAutoHandleStateEvent>(OnAfterState);
        SubscribeLocalEvent<MedievalDietComponent, ComponentShutdown>(OnShutdown);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _window?.Close();
    }

    private void OnAlertClicked(EntityUid uid, MedievalDietComponent component, MedievalDietAlertEvent args)
    {
        args.Handled = true;
        if (!_timing.IsFirstTimePredicted)
            return;

        ToggleWindow(uid);
    }

    public void ToggleWindow(EntityUid uid)
    {
        if (uid != _player.LocalEntity ||
            !TryComp<MedievalDietComponent>(uid, out var component) ||
            !component.BloodDiet && !HasComp<HungerComponent>(uid))
            return;

        if (_window != null)
        {
            var sameOwner = _owner == uid;
            _window.Close();
            if (sameOwner)
                return;
        }

        var window = new MedievalDietWindow();
        _window = window;
        window.OnClose += () =>
        {
            if (_window != window)
                return;

            _window = null;
            _owner = null;
        };
        Populate(component);
        _owner = uid;
        Refresh(uid, component);
        window.OpenCentered();
    }

    private void OnAfterState(EntityUid uid, MedievalDietComponent component, ref AfterAutoHandleStateEvent args)
    {
        if (uid == _player.LocalEntity)
            OnDietStateChanged?.Invoke(uid);

        if (uid == _owner && uid == _player.LocalEntity)
            Refresh(uid, component);
    }

    private void OnShutdown(EntityUid uid, MedievalDietComponent component, ComponentShutdown args)
    {
        if (uid == _owner)
            _window?.Close();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_window == null)
            return;

        if (_owner is not { } uid || uid != _player.LocalEntity ||
            !TryComp<MedievalDietComponent>(uid, out var component) ||
            !component.BloodDiet && !HasComp<HungerComponent>(uid))
        {
            _window.Close();
            return;
        }

        if (IsHungry(uid, component) != _shownHungry)
            Refresh(uid, component);
    }

    private bool IsHungry(EntityUid uid, MedievalDietComponent component)
    {
        return !component.BloodDiet &&
            (!TryComp<HungerComponent>(uid, out var hunger) ||
             _hunger.GetHungerThreshold(hunger) <= component.HungryThreshold);
    }

    private void Populate(MedievalDietComponent component)
    {
        var profile = _bonuses.GetProfile(component);
        if (component.BloodDiet)
            _window?.PopulateBlood();
        else
            _window?.Populate(_proto.EnumeratePrototypes<MedievalFoodGroupPrototype>()
                .Where(group => profile?.Allows(group.ID) != false).OrderBy(g => g.Order), _sprite, profile);
        _shownProfile = component.Profile;
        _shownBloodDiet = component.BloodDiet;
    }

    private void Refresh(EntityUid uid, MedievalDietComponent component)
    {
        if (_shownProfile != component.Profile || _shownBloodDiet != component.BloodDiet)
            Populate(component);

        _shownHungry = IsHungry(uid, component);
        _window?.UpdateState(component, _shownHungry, _bonuses);
    }
}
