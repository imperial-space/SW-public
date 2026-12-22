using System.Linq;
using Content.Shared.Imperial.Medieval.Diet;
using Content.Shared.Nutrition.Components;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.Diet;

public sealed class MedievalDietUiSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedMedievalDietBonusSystem _bonuses = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;

    private MedievalDietWindow? _window;
    private EntityUid? _owner;
    private ProtoId<MedievalDietProfilePrototype>? _shownProfile;
    private bool _shownBloodDiet;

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
        if (!_timing.IsFirstTimePredicted || uid != _player.LocalEntity)
            return;

        if (_window != null)
        {
            _window.Close();
            return;
        }

        _window = new MedievalDietWindow();
        _window.OnClose += () =>
        {
            _window = null;
            _owner = null;
        };
        Populate(component);
        _owner = uid;
        Refresh(uid, component);
        _window.OpenCentered();
    }

    private void OnAfterState(EntityUid uid, MedievalDietComponent component, ref AfterAutoHandleStateEvent args)
    {
        if (uid == _owner)
            Refresh(uid, component);
    }

    private void OnShutdown(EntityUid uid, MedievalDietComponent component, ComponentShutdown args)
    {
        if (uid == _owner)
            _window?.Close();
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

        var hungry = !component.BloodDiet && TryComp<HungerComponent>(uid, out var hunger) && hunger.CurrentThreshold <= component.HungryThreshold;
        _window?.UpdateState(component, hungry, _bonuses);
    }
}
