using Content.Shared.Imperial.Medieval.Plague;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Configuration;

namespace Content.Client.Imperial.Medieval.Plague;

public sealed class PlagueVisionOverlay : Overlay
{
    [Dependency]
    private readonly IEntityManager _entities = default!;
    [Dependency]
    private readonly IPlayerManager _player = default!;
    [Dependency]
    private readonly IPrototypeManager _prototypes = default!;
    [Dependency]
    private readonly IConfigurationManager _configuration = default!;
    private readonly ShaderInstance _blurX;
    private readonly ShaderInstance _blurY;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    public PlagueVisionOverlay()
    {
        IoCManager.InjectDependencies(this);
        _blurX = _prototypes.Index<ShaderPrototype>("BlurryVisionX").InstanceUnique();
        _blurY = _prototypes.Index<ShaderPrototype>("BlurryVisionY").InstanceUnique();
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
        => _player.LocalEntity is { } uid && _entities.TryGetComponent(uid, out MedievalPlagueModifierComponent? comp) && comp.Vision > 0f &&
            _entities.TryGetComponent(uid, out EyeComponent? eye) && args.Viewport.Eye == eye.Eye;

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null || !_entities.TryGetComponent(_player.LocalEntity, out MedievalPlagueModifierComponent? comp)) return;
        var handle = args.WorldHandle;
        foreach (var shader in new[] { _blurX, _blurY })
        {
            shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
            var intensity = comp.VisionIsImpairment ? 1f : Math.Clamp(_configuration.GetCVar(MedievalPlagueCVars.VisualIntensity), 0f, 1f);
            shader.SetParameter("BLUR_AMOUNT", comp.Vision * intensity);
            handle.UseShader(shader);
            handle.DrawRect(args.WorldBounds, Color.White);
        }
        handle.UseShader(null);
    }
}
